using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace WebExpress.WebCore.WebHtml.Parser
{
    /// <summary>
    /// Parses an HTML string and reconstructs the corresponding
    /// <see cref="IHtmlNode"/> object tree using the classes from
    /// <c>WebExpress.WebCore.WebHtml</c>.
    /// </summary>
    /// <remarks>
    /// The parser consumes the token stream produced by <see cref="HtmlTokenizer"/>
    /// and builds a DOM-like hierarchy of <see cref="IHtmlNode"/> objects.  It is
    /// deliberately tolerant: unknown tags are mapped to a generic
    /// <see cref="HtmlElement"/>, and unclosed tags are automatically closed when
    /// an end token for an ancestor is encountered (or when the token stream ends).
    /// </remarks>
    public class HtmlParser
    {
        /// <summary>
        /// The deepest nesting of elements the parser builds; deeper elements are kept without
        /// content and their content becomes their siblings.
        /// </summary>
        public const int MaxNestingDepth = 256;

        // ------------------------------------------------------------------
        // Public entry points
        // ------------------------------------------------------------------

        /// <summary>
        /// Parses the supplied HTML string and returns the top-level nodes.
        /// </summary>
        /// <param name="html">The HTML string to parse.</param>
        /// <returns>
        /// A read-only list of <see cref="IHtmlNode"/> objects that form the
        /// top-level content of the parsed document.
        /// </returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="html"/> is <c>null</c>.</exception>
        /// <exception cref="HtmlParseException">Thrown when the HTML is so malformed that recovery is impossible.</exception>
        public IReadOnlyList<IHtmlNode> Parse(string html)
        {
            if (html is null)
            {
                throw new ArgumentNullException(nameof(html));
            }

            var tokenizer = new HtmlTokenizer(html);
            tokenizer.BeginParserDriven();
            return ParseTokens(tokenizer);
        }

        /// <summary>
        /// Parses the supplied HTML string and returns the single root node.
        /// </summary>
        /// <param name="html">The HTML string to parse.</param>
        /// <returns>
        /// The first top-level <see cref="IHtmlNode"/>, or <c>null</c> if the
        /// input produces no nodes.
        /// </returns>
        public IHtmlNode ParseSingle(string html)
        {
            var nodes = Parse(html);
            return nodes.Count > 0 ? nodes[0] : null;
        }

        // ------------------------------------------------------------------
        // Core parsing logic
        // ------------------------------------------------------------------

        /// <summary>
        /// Builds the node tree from the token stream with an explicit stack of open elements.
        /// </summary>
        /// <remarks>
        /// The tree used to be built by a recursive call per start tag. HTML reaches the parser
        /// from users - pasted into the editor, stored as a comment, converted to Markdown - and a
        /// few hundred kilobytes of nested tags exhausted the stack; a stack overflow cannot be
        /// caught in .NET and ended the server process. An element opened deeper than
        /// <see cref="MaxNestingDepth"/> is kept as an empty element, its content becoming its
        /// siblings, so every renderer that recurses through the tree stays bounded as well.
        ///
        /// An end tag closes the innermost open element of its name together with everything
        /// opened inside it, as a browser does; an end tag without an open element of its name is
        /// ignored. A stray end tag used to stop the parse and drop the rest of the document.
        /// </remarks>
        /// <param name="tokenizer">The tokenizer, driven token by token: whether a start tag
        /// opens raw text and whether a CDATA section is text depends on the namespace the
        /// parser is in, which the tokenizer cannot know.</param>
        /// <returns>The top-level nodes.</returns>
        private static List<IHtmlNode> ParseTokens(HtmlTokenizer tokenizer)
        {
            var roots = new List<IHtmlNode>();
            var open = new List<(HtmlElement Element, string TagName, Content Namespace, List<IHtmlNode> Children)>();

            List<IHtmlNode> Target() => open.Count > 0 ? open[^1].Children : roots;

            void Close(int count)
            {
                for (var i = 0; i < count; i++)
                {
                    var (element, _, _, children) = open[^1];
                    open.RemoveAt(open.Count - 1);
                    element.Add([.. children]);
                }
            }

            // closes the innermost open element named in names, unless an element of the
            // boundary is open inside it: a list item opened in a nested list must not close
            // the item of the outer one
            void CloseInScope(HashSet<string> names, HashSet<string> boundary)
            {
                for (var i = open.Count - 1; i >= 0; i--)
                {
                    if (names.Contains(open[i].TagName))
                    {
                        Close(open.Count - i);

                        return;
                    }

                    if (boundary.Contains(open[i].TagName))
                    {
                        return;
                    }
                }
            }

            // closes everything opened inside the innermost open element named in keepers; a
            // row, cell or table section is never part of the cell before it, and whatever that
            // cell left open ends with it
            void CloseAbove(HashSet<string> keepers)
            {
                for (var i = open.Count - 1; i >= 0; i--)
                {
                    if (keepers.Contains(open[i].TagName))
                    {
                        Close(open.Count - i - 1);

                        return;
                    }

                    if (string.Equals(open[i].TagName, "template", StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
            }

            // inside an html integration point (svg foreignObject, desc and title, or a mathml
            // annotation-xml that declares html) the content is html again
            bool IsHtmlIntegrationPoint(int i)
            {
                var (element, name, ns, _) = open[i];

                return (ns == Content.Svg && SvgIntegrationPoints.Contains(name))
                    || (ns == Content.MathMl
                        && string.Equals(name, "annotation-xml", StringComparison.OrdinalIgnoreCase)
                        && HtmlAnnotationEncodings.Contains(element.GetUserAttribute("encoding")));
            }

            // the token elements of mathml hold text and html, but no further mathml
            bool IsMathMlTextIntegrationPoint(int i)
            {
                return open[i].Namespace == Content.MathMl && MathMlTextIntegrationPoints.Contains(open[i].TagName);
            }

            // whether a start tag is read by the rules of svg or mathml rather than of html
            bool InForeignContent(string tagName)
            {
                if (open.Count == 0 || open[^1].Namespace == Content.Html)
                {
                    return false;
                }

                var current = open.Count - 1;

                if (IsMathMlTextIntegrationPoint(current) && !MathMlTokenContent.Contains(tagName))
                {
                    return false;
                }

                if (open[current].Namespace == Content.MathMl
                    && string.Equals(open[current].TagName, "annotation-xml", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(tagName, "svg", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                return !IsHtmlIntegrationPoint(current);
            }

            // an html element cannot live inside svg or mathml: a browser closes the foreign
            // elements up to the next html element or integration point and reads the tag as
            // html there. Without this, <svg><p> put the paragraph into the graphic, where it is
            // not drawn, and everything after it vanished with it.
            void BreakOut()
            {
                while (open.Count > 0
                    && open[^1].Namespace != Content.Html
                    && !IsHtmlIntegrationPoint(open.Count - 1)
                    && !IsMathMlTextIntegrationPoint(open.Count - 1))
                {
                    Close(1);
                }
            }

            // returns the namespace a start tag is read in, after closing what it ends
            Content Start(HtmlToken token)
            {
                if (InForeignContent(token.TagName))
                {
                    if (!BreaksOutOfForeignContent(token))
                    {
                        return open[^1].Namespace;
                    }

                    BreakOut();
                }

                CloseImplied(token.TagName);

                return token.TagName.ToLowerInvariant() switch
                {
                    "svg" => Content.Svg,
                    "math" => Content.MathMl,
                    _ => Content.Html
                };
            }

            void CloseIfCurrent(HashSet<string> names)
            {
                if (open.Count > 0 && names.Contains(open[^1].TagName))
                {
                    Close(1);
                }
            }

            // html lets the end tag of some elements be left out; the next start tag closes
            // them, as a browser does. Without this, <li>a<li>b nested the second item in the
            // first and every renderer of the tree indented the list one level deeper.
            void CloseImplied(string tagName)
            {
                if (ClosesParagraph.Contains(tagName))
                {
                    CloseInScope(Paragraph, ButtonScope);
                }

                switch (tagName.ToLowerInvariant())
                {
                    case "li":
                        CloseInScope(ListItem, ListItemScope);
                        break;
                    case "dt" or "dd":
                        CloseInScope(DefinitionItem, DefinitionScope);
                        break;
                    case "option":
                        CloseIfCurrent(Option);
                        break;
                    case "optgroup":
                        CloseIfCurrent(Option);
                        CloseIfCurrent(OptionGroup);
                        break;
                    case "tr":
                        CloseAbove(RowParent);
                        break;
                    case "td" or "th":
                        CloseAbove(CellParent);
                        break;
                    case "thead" or "tbody" or "tfoot" or "caption" or "colgroup":
                        CloseAbove(SectionParent);
                        break;
                    case "rt" or "rp":
                        CloseInScope(RubyAnnotation, RubyScope);
                        break;
                    case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                        CloseIfCurrent(Heading);
                        break;
                }
            }

            while (true)
            {
                tokenizer.AllowCData = open.Count > 0 && open[^1].Namespace != Content.Html;

                var token = tokenizer.NextToken();

                switch (token.Type)
                {
                    case HtmlTokenType.EndOfFile:
                        Close(open.Count);
                        return roots;

                    case HtmlTokenType.Doctype:
                        // DOCTYPE tokens are informational; no node is emitted.
                        break;

                    case HtmlTokenType.Comment:
                        Target().Add(new HtmlComment(token.Value));
                        break;

                    case HtmlTokenType.Text:
                        if (!string.IsNullOrEmpty(token.Value))
                        {
                            // the content of script, style and the other raw text elements is
                            // no html and must neither be decoded nor encoded; everything else is
                            // stored decoded, since HtmlText encodes what it writes
                            Target().Add(open.Count > 0 && open[^1].Namespace == Content.Html && IsRawText(open[^1].TagName)
                                ? new HtmlRaw(token.Value)
                                : new HtmlText(WebUtility.HtmlDecode(token.Value)));
                        }
                        break;

                    case HtmlTokenType.CData:
                        // the section is text as written; HtmlText encodes it when it is written
                        Target().Add(new HtmlText(token.Value));
                        break;

                    case HtmlTokenType.SelfClosingTag or HtmlTokenType.StartTag or HtmlTokenType.EndTag
                        when !HtmlName.IsValidElementName(token.TagName):
                        // a name that could not be written back safely is dropped; its content
                        // stays with the enclosing element
                        break;

                    case HtmlTokenType.SelfClosingTag or HtmlTokenType.StartTag:
                        var content = Start(token);
                        var element = Create(token, content);
                        Target().Add(element);

                        // html ignores the slash of <div/> and opens the element, as only void
                        // elements have no content; svg and mathml honour it
                        var opens = content == Content.Html
                            ? element.CloseTag && !HtmlTokenizer.IsVoidElement(token.TagName)
                            : !token.HasSelfClosingFlag;

                        if (!opens)
                        {
                            break;
                        }

                        if (open.Count < MaxNestingDepth)
                        {
                            open.Add((element, AdjustTagName(token.TagName, content), content, []));
                        }

                        // only the html elements hold raw text; inside svg a style or script
                        // holds markup and entities like any other element
                        if (content == Content.Html && HtmlTokenizer.IsRawTextElement(token.TagName))
                        {
                            tokenizer.EnterRawText(token.TagName);
                        }
                        break;

                    case HtmlTokenType.EndTag:
                        if (token.TagName.ToLowerInvariant() is "p" or "br" && InForeignContent(token.TagName))
                        {
                            // the two end tags html reads even without a matching start tag
                            // leave svg and mathml as well, then are read as html
                            BreakOut();
                        }

                        if (string.Equals(token.TagName, "br", StringComparison.OrdinalIgnoreCase))
                        {
                            // a browser reads the stray </br> as <br>
                            Target().Add(Create(new HtmlToken(HtmlTokenType.SelfClosingTag, token.TagName, []), Content.Html));
                            break;
                        }

                        var index = open.FindLastIndex(x => string.Equals(x.TagName, token.TagName, StringComparison.OrdinalIgnoreCase));

                        if (index >= 0)
                        {
                            Close(open.Count - index);
                        }
                        break;
                }
            }
        }

        /// <summary>
        /// Tells whether an element holds raw text, whose content the browser reads literally.
        /// </summary>
        /// <param name="tagName">The name of the element.</param>
        /// <returns>True for script, style, xmp, iframe, noembed, noframes and plaintext.</returns>
        private static bool IsRawText(string tagName)
        {
            return tagName?.ToLowerInvariant() is "script" or "style" or "xmp" or "iframe" or "noembed" or "noframes" or "plaintext";
        }

        // ------------------------------------------------------------------
        // Element creation and attribute mapping
        // ------------------------------------------------------------------

        /// <summary>
        /// Creates the element for a start tag.
        /// </summary>
        /// <remarks>
        /// A parsed element is written back as it was read: it is marked inline, so that no
        /// line break or indentation is added between nodes whose whitespace the markup already
        /// carries as text, and it carries exactly the attributes of the markup - none of the
        /// defaults its constructor sets, such as the type of a script.
        /// </remarks>
        /// <param name="token">The start tag.</param>
        /// <param name="content">The namespace the start tag is read in.</param>
        /// <returns>The element.</returns>
        private static HtmlElement Create(HtmlToken token, Content content)
        {
            // an svg or mathml element is no html element of the same name: an svg style or
            // title holds markup, not the text the html classes render, so it stays generic
            var foreign = content != Content.Html && token.TagName.ToLowerInvariant() is not ("svg" or "math");
            var element = foreign
                ? new HtmlElement(AdjustTagName(token.TagName, content))
                : HtmlElementFactory.Create(token.TagName);

            element.Inline = true;
            element.ClearAttributes();
            ApplyAttributes(element, token.Attributes, content);

            return element;
        }

        /// <summary>
        /// Applies the attributes of a start tag to an element.
        /// </summary>
        /// <remarks>
        /// The value is decoded, since <see cref="HtmlAttribute"/> encodes what it writes;
        /// stored as read, an <c>&amp;amp;</c> came back as <c>&amp;amp;amp;</c>. An empty value
        /// is kept, because <c>alt=""</c> or <c>value=""</c> mean something else than a missing
        /// attribute. A repeated attribute is ignored, as a browser keeps the first one.
        /// </remarks>
        /// <param name="element">The element.</param>
        /// <param name="attributes">The attributes of the start tag.</param>
        /// <param name="content">The namespace the start tag is read in.</param>
        private static void ApplyAttributes(HtmlElement element, IReadOnlyList<HtmlTokenAttribute> attributes, Content content)
        {
            if (attributes is null || attributes.Count == 0)
            {
                return;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var attr in attributes)
            {
                if (!HtmlName.IsValidAttributeName(attr.Name) || !seen.Add(attr.Name))
                {
                    continue;
                }

                var name = AdjustAttributeName(attr.Name, content);

                element.Add(attr.IsBoolean
                    ? new HtmlAttributeNoneValue(name)
                    : new HtmlAttribute(name, WebUtility.HtmlDecode(attr.Value)));
            }
        }

        // ------------------------------------------------------------------
        // Foreign content (svg and mathml)
        // ------------------------------------------------------------------

        /// <summary>
        /// The namespace a start tag is read in.
        /// </summary>
        private enum Content
        {
            Html,
            Svg,
            MathMl
        }

        /// <summary>
        /// Restores the case of an svg tag name.
        /// </summary>
        /// <remarks>
        /// The tokenizer lowers every name, as html demands; svg and mathml are case-sensitive,
        /// so a browser restores the mixed-case names inside them from fixed tables (the
        /// "adjust svg tag names" and "adjust svg attributes" steps of the html standard).
        /// Written back lowered, a viewbox or a lineargradient is no longer understood, and
        /// the graphic is drawn without its scaling or its gradient.
        /// </remarks>
        /// <param name="tagName">The tag name as the tokenizer read it.</param>
        /// <param name="content">The namespace the start tag is read in.</param>
        /// <returns>The tag name in the case the namespace requires.</returns>
        private static string AdjustTagName(string tagName, Content content)
        {
            return content == Content.Svg && SvgTagNames.TryGetValue(tagName, out var adjusted)
                ? adjusted
                : tagName;
        }

        /// <summary>
        /// Restores the case of an svg or mathml attribute name.
        /// </summary>
        /// <param name="name">The attribute name as the tokenizer read it.</param>
        /// <param name="content">The namespace the start tag is read in.</param>
        /// <returns>The attribute name in the case the namespace requires.</returns>
        private static string AdjustAttributeName(string name, Content content)
        {
            var table = content switch
            {
                Content.Svg => SvgAttributeNames,
                Content.MathMl => MathMlAttributeNames,
                _ => null
            };

            return table is not null && table.TryGetValue(name, out var adjusted)
                ? adjusted
                : name;
        }

        private static Dictionary<string, string> CaseTable(params string[] names) =>
            names.ToDictionary(x => x.ToLowerInvariant(), x => x, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Determines whether a start tag inside svg or mathml stands for html, which a browser
        /// moves out of the foreign element (the list of the html standard; font only with a
        /// presentational attribute, as svg has a font element of its own).
        /// </summary>
        /// <param name="token">The start tag.</param>
        /// <returns>True if the tag leaves the foreign content.</returns>
        private static bool BreaksOutOfForeignContent(HtmlToken token)
        {
            if (string.Equals(token.TagName, "font", StringComparison.OrdinalIgnoreCase))
            {
                return token.Attributes?.Any(x => x.Name is "color" or "face" or "size") == true;
            }

            return BreakOutTags.Contains(token.TagName);
        }

        /// <summary>
        /// The html start tags that end svg and mathml content.
        /// </summary>
        private static readonly HashSet<string> BreakOutTags = Names(
            "b", "big", "blockquote", "body", "br", "center", "code", "dd", "div", "dl", "dt",
            "em", "embed", "h1", "h2", "h3", "h4", "h5", "h6", "head", "hr", "i", "img", "li",
            "listing", "menu", "meta", "nobr", "ol", "p", "pre", "ruby", "s", "small", "span",
            "strong", "strike", "sub", "sup", "table", "tt", "u", "ul", "var");

        /// <summary>
        /// The svg elements whose content is html again.
        /// </summary>
        private static readonly HashSet<string> SvgIntegrationPoints = Names("foreignObject", "desc", "title");

        /// <summary>
        /// The mathml token elements, whose content is html except for the two mathml
        /// elements in <see cref="MathMlTokenContent"/>.
        /// </summary>
        private static readonly HashSet<string> MathMlTextIntegrationPoints = Names("mi", "mo", "mn", "ms", "mtext");

        /// <summary>
        /// The mathml elements that stay mathml inside a token element.
        /// </summary>
        private static readonly HashSet<string> MathMlTokenContent = Names("mglyph", "malignmark");

        /// <summary>
        /// The encodings under which a mathml annotation-xml holds html.
        /// </summary>
        private static readonly HashSet<string> HtmlAnnotationEncodings = Names("text/html", "application/xhtml+xml");

        /// <summary>
        /// The mixed-case svg tag names of the html standard.
        /// </summary>
        private static readonly Dictionary<string, string> SvgTagNames = CaseTable(
            "altGlyph", "altGlyphDef", "altGlyphItem", "animateColor", "animateMotion",
            "animateTransform", "clipPath", "feBlend", "feColorMatrix", "feComponentTransfer",
            "feComposite", "feConvolveMatrix", "feDiffuseLighting", "feDisplacementMap",
            "feDistantLight", "feDropShadow", "feFlood", "feFuncA", "feFuncB", "feFuncG",
            "feFuncR", "feGaussianBlur", "feImage", "feMerge", "feMergeNode", "feMorphology",
            "feOffset", "fePointLight", "feSpecularLighting", "feSpotLight", "feTile",
            "feTurbulence", "foreignObject", "glyphRef", "linearGradient", "radialGradient",
            "textPath");

        /// <summary>
        /// The mixed-case svg attribute names of the html standard.
        /// </summary>
        private static readonly Dictionary<string, string> SvgAttributeNames = CaseTable(
            "attributeName", "attributeType", "baseFrequency", "baseProfile", "calcMode",
            "clipPathUnits", "diffuseConstant", "edgeMode", "filterUnits", "glyphRef",
            "gradientTransform", "gradientUnits", "kernelMatrix", "kernelUnitLength", "keyPoints",
            "keySplines", "keyTimes", "lengthAdjust", "limitingConeAngle", "markerHeight",
            "markerUnits", "markerWidth", "maskContentUnits", "maskUnits", "numOctaves",
            "pathLength", "patternContentUnits", "patternTransform", "patternUnits", "pointsAtX",
            "pointsAtY", "pointsAtZ", "preserveAlpha", "preserveAspectRatio", "primitiveUnits",
            "refX", "refY", "repeatCount", "repeatDur", "requiredExtensions", "requiredFeatures",
            "specularConstant", "specularExponent", "spreadMethod", "startOffset",
            "stdDeviation", "stitchTiles", "surfaceScale", "systemLanguage", "tableValues",
            "targetX", "targetY", "textLength", "viewBox", "viewTarget", "xChannelSelector",
            "yChannelSelector", "zoomAndPan");

        /// <summary>
        /// The mixed-case mathml attribute names of the html standard.
        /// </summary>
        private static readonly Dictionary<string, string> MathMlAttributeNames = CaseTable("definitionURL");

        // ------------------------------------------------------------------
        // Optional end tags
        // ------------------------------------------------------------------

        private static HashSet<string> Names(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The start tags that close an open paragraph, since a paragraph cannot hold them.
        /// </summary>
        private static readonly HashSet<string> ClosesParagraph = Names(
            "address", "article", "aside", "blockquote", "center", "details", "dialog", "dir",
            "div", "dl", "dd", "dt", "fieldset", "figcaption", "figure", "footer", "form",
            "h1", "h2", "h3", "h4", "h5", "h6", "header", "hgroup", "hr", "li", "listing", "main",
            "menu", "nav", "ol", "p", "plaintext", "pre", "search", "section", "summary", "table",
            "ul", "xmp");

        /// <summary>
        /// The elements that end the search for an open paragraph (the button scope of the
        /// html standard): a paragraph outside them is not closed from inside.
        /// </summary>
        private static readonly HashSet<string> ButtonScope = Names(
            "applet", "button", "caption", "html", "marquee", "math", "object", "svg", "table",
            "td", "template", "th");

        private static readonly HashSet<string> Paragraph = Names("p");
        private static readonly HashSet<string> ListItem = Names("li");
        private static readonly HashSet<string> ListItemScope = Names(
            "ul", "ol", "menu", "applet", "button", "caption", "html", "marquee", "math",
            "object", "svg", "table", "td", "template", "th");
        private static readonly HashSet<string> DefinitionItem = Names("dt", "dd");
        private static readonly HashSet<string> DefinitionScope = Names(
            "dl", "applet", "button", "caption", "html", "marquee", "math", "object", "svg",
            "table", "td", "template", "th");
        private static readonly HashSet<string> Option = Names("option");
        private static readonly HashSet<string> OptionGroup = Names("optgroup");
        private static readonly HashSet<string> RowParent = Names("table", "thead", "tbody", "tfoot");
        private static readonly HashSet<string> CellParent = Names("tr", "table", "thead", "tbody", "tfoot");
        private static readonly HashSet<string> SectionParent = Names("table");
        private static readonly HashSet<string> RubyAnnotation = Names("rt", "rp");
        private static readonly HashSet<string> RubyScope = Names("ruby");
        private static readonly HashSet<string> Heading = Names("h1", "h2", "h3", "h4", "h5", "h6");
    }
}
