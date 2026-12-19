using System.Linq;
using System.Text;
using WebExpress.WebCore.WebHtml;
using WebExpress.WebCore.WebHtml.Parser;

namespace WebExpress.WebCore.Test.Html.Parser
{
    /// <summary>
    /// Round-trip tests: markup read by the <see cref="HtmlParser"/> and written back through
    /// the element classes must come back unchanged, character for character. Every element
    /// class with its own rendering is covered, since those are the places where parsed
    /// content used to be dropped.
    /// </summary>
    public class UnitTestHtmlRoundTrip
    {
        private static readonly HtmlParser Parser = new();

        /// <summary>
        /// Parses the markup and writes the resulting nodes back.
        /// </summary>
        /// <param name="html">The markup.</param>
        /// <returns>The markup as the element classes write it.</returns>
        private static string RoundTrip(string html)
        {
            var builder = new StringBuilder();

            foreach (var node in Parser.Parse(html))
            {
                node.ToString(builder, 0);
            }

            return builder.ToString();
        }

        /// <summary>
        /// Well-formed markup comes back exactly as it was read.
        /// </summary>
        [Theory]
        // tables, whose sections used to be replaced by an empty thead and tbody
        [InlineData("<table><tbody><tr><td>42</td></tr></tbody></table>")]
        [InlineData("<table><caption>c</caption><colgroup><col span=\"2\"></colgroup><thead><tr><th scope=\"col\">h</th></tr></thead><tbody><tr><td colspan=\"2\">1</td></tr></tbody><tfoot><tr><td>f</td></tr></tfoot></table>")]
        // documents, whose head and body used to be replaced by empty ones
        [InlineData("<html lang=\"de\"><head><meta charset=\"utf-8\"><title>T &amp; U</title><link rel=\"stylesheet\" href=\"a.css\"><style>body { color: red; }</style><script src=\"a.js\" defer></script></head><body><p>Hi</p></body></html>")]
        [InlineData("<head><title>T</title><meta name=\"viewport\" content=\"width=device-width\"></head>")]
        [InlineData("<title>T</title>")]
        [InlineData("<body class=\"b\"><main>m</main></body>")]
        // empty attribute values, which used to be dropped
        [InlineData("<img alt=\"\" src=\"logo.png\">")]
        [InlineData("<input type=\"checkbox\" checked=\"\">")]
        [InlineData("<input type=\"checkbox\" checked>")]
        [InlineData("<select><option value=\"\">All</option><option value=\"1\" selected>One</option></select>")]
        // meta, style and script, which used to be written from their own properties only
        [InlineData("<meta charset=\"utf-8\">")]
        [InlineData("<meta name=\"description\" content=\"a &quot;b&quot; &amp; c\">")]
        [InlineData("<meta http-equiv=\"refresh\" content=\"5\">")]
        [InlineData("<meta property=\"og:title\" content=\"T\">")]
        [InlineData("<style media=\"print\">body {}</style>")]
        [InlineData("<script type=\"module\">if (a < b && c) { x(); }</script>")]
        [InlineData("<script>alert(1)</script>")]
        // entities in attribute values, which used to be encoded a second time
        [InlineData("<a href=\"?q=1&amp;b=2\" title=\"&quot;q&quot;\">x</a>")]
        [InlineData("<div data-x=\"{&quot;a&quot;:1}\">j</div>")]
        [InlineData("<p>a &lt; b &amp; c &gt; d</p>")]
        // whitespace, which used to gain line breaks and indentation
        [InlineData("<p>Text with <b>bold</b><i>italic</i> and <code>code</code>.</p>")]
        [InlineData("<pre><code>line 1\n  line 2</code></pre>")]
        [InlineData("<ul>\n  <li>a</li>\n  <li>b</li>\n</ul>")]
        [InlineData("<textarea name=\"t\">  keep\n  this</textarea>")]
        [InlineData("<div><span>a</span><span>b</span></div>")]
        [InlineData("<div><!-- note --><span>x</span></div>")]
        // elements that had no factory entry or none at all
        [InlineData("<dialog open><search><hgroup><h1>T</h1><p>s</p></hgroup></search></dialog>")]
        [InlineData("<select><button><selectedcontent></selectedcontent></button><option>a</option></select>")]
        [InlineData("<keygen name=\"k\"><p>x</p>")]
        [InlineData("<object data=\"a.swf\"><param name=\"p\" value=\"v\"></object>")]
        // assorted elements with typed attributes
        [InlineData("<details open name=\"g\"><summary>S</summary>Body</details>")]
        [InlineData("<video controls muted poster=\"p.png\"><source src=\"a.mp4\" type=\"video/mp4\"></video>")]
        [InlineData("<ol start=\"3\" reversed><li value=\"7\">x</li></ol>")]
        [InlineData("<iframe src=\"a.html\" sandbox loading=\"lazy\"></iframe>")]
        [InlineData("<form action=\"/a\" method=\"post\" novalidate><input name=\"n\" readonly multiple></form>")]
        [InlineData("<p hidden inert tabindex=\"-1\" draggable=\"false\" translate=\"no\" spellcheck=\"true\" contenteditable=\"true\">x</p>")]
        [InlineData("<svg width=\"10\"><circle r=\"5\"></circle></svg>")]
        [InlineData("<time datetime=\"2026-12-19\">today</time>")]
        [InlineData("<a href=\"f.pdf\" download>f</a>")]
        [InlineData("<br><hr><wbr>")]
        public void WellFormedMarkup_RoundTripsUnchanged(string html)
        {
            Assert.Equal(html, RoundTrip(html));
        }

        /// <summary>
        /// Markup that leaves out optional end tags is read as a browser reads it, so the
        /// written markup has them in place.
        /// </summary>
        [Theory]
        [InlineData("<ul><li>a<li>b</ul>", "<ul><li>a</li><li>b</li></ul>")]
        [InlineData("<ul><li>a<ul><li>b</ul><li>c</ul>", "<ul><li>a<ul><li>b</li></ul></li><li>c</li></ul>")]
        [InlineData("<ol><li><div>a<li>b</ol>", "<ol><li><div>a</div></li><li>b</li></ol>")]
        [InlineData("<p>a<p>b", "<p>a</p><p>b</p>")]
        [InlineData("<p>a<div>b</div>", "<p>a</p><div>b</div>")]
        [InlineData("<p><span>a<div>b</div>", "<p><span>a</span></p><div>b</div>")]
        [InlineData("<p>a<hr>b", "<p>a</p><hr>b")]
        [InlineData("<p><button><div>x</div></button></p>", "<p><button><div>x</div></button></p>")]
        [InlineData("<select><option>a<option>b<optgroup label=\"g\"><option>c</select>", "<select><option>a</option><option>b</option><optgroup label=\"g\"><option>c</option></optgroup></select>")]
        [InlineData("<dl><dt>a<dd>b<dt>c</dl>", "<dl><dt>a</dt><dd>b</dd><dt>c</dt></dl>")]
        [InlineData("<table><tr><td>1<td>2<tr><td>3</table>", "<table><tr><td>1</td><td>2</td></tr><tr><td>3</td></tr></table>")]
        [InlineData("<table><tr><td><table><tr><td>in</table><td>out</table>", "<table><tr><td><table><tr><td>in</td></tr></table></td><td>out</td></tr></table>")]
        [InlineData("<table><thead><tr><th>h<tbody><tr><td>c</table>", "<table><thead><tr><th>h</th></tr></thead><tbody><tr><td>c</td></tr></tbody></table>")]
        [InlineData("<ruby>k<rp>(<rt>kan<rp>)</ruby>", "<ruby>k<rp>(</rp><rt>kan</rt><rp>)</rp></ruby>")]
        [InlineData("<h1>a<h2>b", "<h1>a</h1><h2>b</h2>")]
        public void OptionalEndTags_AreClosedAsInBrowser(string html, string expected)
        {
            Assert.Equal(expected, RoundTrip(html));
        }

        /// <summary>
        /// Svg and mathml names are case-sensitive: inside them the mixed case the tokenizer
        /// lowered is restored, as a browser does, while html names elsewhere stay lowered.
        /// </summary>
        [Theory]
        [InlineData("<svg viewBox=\"0 0 10 10\" preserveAspectRatio=\"none\"><path d=\"M0 0\" pathLength=\"5\"></path></svg>", "<svg viewBox=\"0 0 10 10\" preserveAspectRatio=\"none\"><path d=\"M0 0\" pathLength=\"5\"></path></svg>")]
        [InlineData("<SVG VIEWBOX=\"0 0 1 1\"><LINEARGRADIENT GRADIENTUNITS=\"userSpaceOnUse\"></LINEARGRADIENT></SVG>", "<svg viewBox=\"0 0 1 1\"><linearGradient gradientUnits=\"userSpaceOnUse\"></linearGradient></svg>")]
        [InlineData("<svg><defs><clipPath id=\"c\" clipPathUnits=\"objectBoundingBox\"><rect width=\"1\"></rect></clipPath><radialGradient id=\"g\"><stop offset=\"0\"></stop></radialGradient></defs></svg>", "<svg><defs><clipPath id=\"c\" clipPathUnits=\"objectBoundingBox\"><rect width=\"1\"></rect></clipPath><radialGradient id=\"g\"><stop offset=\"0\"></stop></radialGradient></defs></svg>")]
        [InlineData("<svg><filter><feGaussianBlur stdDeviation=\"2\"></feGaussianBlur></filter><text><textPath startOffset=\"1\">t</textPath></text></svg>", "<svg><filter><feGaussianBlur stdDeviation=\"2\"></feGaussianBlur></filter><text><textPath startOffset=\"1\">t</textPath></text></svg>")]
        [InlineData("<svg><foreignObject><div viewBox=\"x\"><clipPath></clipPath></div></foreignObject><g viewBox=\"0 0 1 1\"></g></svg>", "<svg><foreignObject><div viewbox=\"x\"><clippath></clippath></div></foreignObject><g viewBox=\"0 0 1 1\"></g></svg>")]
        [InlineData("<div viewBox=\"x\"><lineargradient></lineargradient></div><svg viewBox=\"0 0 1 1\"></svg>", "<div viewbox=\"x\"><lineargradient></lineargradient></div><svg viewBox=\"0 0 1 1\"></svg>")]
        [InlineData("<math definitionURL=\"u\"><mi definitionurl=\"v\">x</mi></math>", "<math definitionURL=\"u\"><mi definitionURL=\"v\">x</mi></math>")]
        [InlineData("<svg><a href=\"#\" viewBox=\"0 0 1 1\">l</a></svg>", "<svg><a href=\"#\" viewBox=\"0 0 1 1\">l</a></svg>")]
        public void ForeignContent_RestoresMixedCase(string html, string expected)
        {
            Assert.Equal(expected, RoundTrip(html));
        }

        /// <summary>
        /// An html start tag inside svg or mathml closes the foreign elements up to the next
        /// html element or integration point and is read as html there, as in a browser.
        /// </summary>
        [Theory]
        [InlineData("<svg><p>x</p></svg>", "<svg></svg><p>x</p>")]
        [InlineData("<svg><circle r=\"1\"></circle><div>a</div><rect></rect></svg>", "<svg><circle r=\"1\"></circle></svg><div>a</div><rect></rect>")]
        [InlineData("<div><svg><span>x</span></svg></div>", "<div><svg></svg><span>x</span></div>")]
        [InlineData("<svg><g><img src=\"x\"></g></svg>", "<svg><g></g></svg><img src=\"x\">")]
        [InlineData("<ul><li><svg><li>b</ul>", "<ul><li><svg></svg></li><li>b</li></ul>")]
        [InlineData("<svg><font face=\"x\">t</font></svg>", "<svg></svg><font face=\"x\">t</font>")]
        [InlineData("<svg><font>t</font></svg>", "<svg><font>t</font></svg>")]
        [InlineData("<svg><foreignObject><p>x</p><div>y</div></foreignObject></svg>", "<svg><foreignObject><p>x</p><div>y</div></foreignObject></svg>")]
        [InlineData("<svg><desc><b>d</b></desc><text>t</text></svg>", "<svg><desc><b>d</b></desc><text>t</text></svg>")]
        [InlineData("<math><mi><b>x</b></mi></math>", "<math><mi><b>x</b></mi></math>")]
        [InlineData("<math><mrow><p>x</p></mrow></math>", "<math><mrow></mrow></math><p>x</p>")]
        [InlineData("<math><annotation-xml encoding=\"text/html\"><div>x</div></annotation-xml></math>", "<math><annotation-xml encoding=\"text/html\"><div>x</div></annotation-xml></math>")]
        [InlineData("<math><annotation-xml><div>x</div></annotation-xml></math>", "<math><annotation-xml></annotation-xml></math><div>x</div>")]
        [InlineData("<p>a<svg><g></p>b", "<p>a<svg><g></g></svg></p>b")]
        [InlineData("<svg></br></svg>", "<svg></svg><br>")]
        [InlineData("a</br>b", "a<br>b")]
        public void ForeignContent_HtmlBreaksOut(string html, string expected)
        {
            Assert.Equal(expected, RoundTrip(html));
        }

        /// <summary>
        /// Inside svg and mathml a style, script or title holds markup and entities, not raw
        /// text, and a CDATA section is text; html elements of the same name stay raw text.
        /// </summary>
        [Theory]
        [InlineData("<svg><title>A <b>b</b></title></svg>", "<svg><title>A <b>b</b></title></svg>")]
        [InlineData("<svg><style><![CDATA[.a > b{}]]></style></svg>", "<svg><style>.a &gt; b{}</style></svg>")]
        [InlineData("<svg><script><![CDATA[if (a < b) x();]]></script></svg>", "<svg><script>if (a &lt; b) x();</script></svg>")]
        [InlineData("<svg><style>.a &gt; b{}</style><rect></rect></svg>", "<svg><style>.a &gt; b{}</style><rect></rect></svg>")]
        [InlineData("<svg><desc><![CDATA[x]]></desc></svg>", "<svg><desc>x</desc></svg>")]
        [InlineData("<style>a > b { content: \"&amp;\" }</style>", "<style>a > b { content: \"&amp;\" }</style>")]
        [InlineData("<svg></svg><style>a > b {}</style>", "<svg></svg><style>a > b {}</style>")]
        [InlineData("<title>a <b></title>", "<title>a &lt;b&gt;</title>")]
        public void ForeignContent_HasNoRawText(string html, string expected)
        {
            Assert.Equal(expected, RoundTrip(html));
        }

        /// <summary>
        /// Outside svg and mathml a CDATA section, an unknown "&lt;!" construct and a "&lt;?"
        /// processing instruction are comments ending at the first '&gt;', as in a browser.
        /// </summary>
        [Theory]
        [InlineData("a<![CDATA[x]]>b", "a<!-- [CDATA[x]] -->b")]
        [InlineData("<p><![CDATA[a > b]]></p>", "<p><!-- [CDATA[a  --> b]]&gt;</p>")]
        [InlineData("<!x>text", "<!-- x -->text")]
        [InlineData("<?xml version=\"1.0\"?><p>a</p>", "<!-- ?xml version=\"1.0\"? --><p>a</p>")]
        [InlineData("<svg><foreignObject><![CDATA[x]]><div><![CDATA[y]]></div></foreignObject></svg>", "<svg><foreignObject>x<div><!-- [CDATA[y]] --></div></foreignObject></svg>")]
        [InlineData("a<!b", "a<!-- b -->")]
        [InlineData("a < b", "a &lt; b")]
        public void BogusComments_AreHiddenAsInBrowser(string html, string expected)
        {
            Assert.Equal(expected, RoundTrip(html));
        }

        /// <summary>
        /// Html ignores the slash of a start tag that is not void and opens the element, so the
        /// following content becomes its child; svg and mathml honour the slash.
        /// </summary>
        [Theory]
        [InlineData("<div/>x", "<div>x</div>")]
        [InlineData("<div/><p>a</p>", "<div><p>a</p></div>")]
        [InlineData("<my-widget/>text", "<my-widget>text</my-widget>")]
        [InlineData("<br/>a<img src=\"a\"/>", "<br>a<img src=\"a\">")]
        [InlineData("<script/>alert(1)</script>", "<script>alert(1)</script>")]
        [InlineData("<textarea/><b>x</b></textarea>", "<textarea>&lt;b&gt;x&lt;/b&gt;</textarea>")]
        [InlineData("<svg><path d=\"M0\"/><g/></svg>", "<svg><path d=\"M0\"></path><g></g></svg>")]
        [InlineData("<svg><source>x</source></svg>", "<svg><source>x</source></svg>")]
        [InlineData("<math><mi/><mo>+</mo></math>", "<math><mi></mi><mo>+</mo></math>")]
        public void SelfClosingSyntax_IsReadAsInBrowser(string html, string expected)
        {
            Assert.Equal(expected, RoundTrip(html));
        }

        /// <summary>
        /// A mixed-case svg attribute is found under either spelling.
        /// </summary>
        [Fact]
        public void ForeignContent_AttributeIsFoundInAnyCase()
        {
            var svg = Parser.Parse("<svg viewBox=\"0 0 10 10\"></svg>").OfType<HtmlElementMultimediaSvg>().Single();

            Assert.Equal("0 0 10 10", svg.GetUserAttribute("viewBox"));
            Assert.Equal("0 0 10 10", svg.GetUserAttribute("viewbox"));
        }

        /// <summary>
        /// List items without end tags become siblings, not each other's children.
        /// </summary>
        [Fact]
        public void OptionalEndTags_ListItemsAreSiblings()
        {
            var ul = Parser.Parse("<ul><li>a<li>b<li>c</ul>").OfType<HtmlElementTextContentUl>().Single();

            Assert.Equal(3, ul.Elements.OfType<HtmlElementTextContentLi>().Count());
            Assert.All(ul.Elements.OfType<HtmlElementTextContentLi>(), li => Assert.Empty(li.Elements.OfType<HtmlElementTextContentLi>()));
        }

        /// <summary>
        /// Attribute values are stored decoded, so the typed properties return the real value.
        /// </summary>
        [Fact]
        public void AttributeValue_IsDecoded()
        {
            var a = Parser.Parse("<a href=\"?q=1&amp;b=2\" title=\"&lt;x&gt; &#228;\">x</a>").OfType<HtmlElementTextSemanticsA>().Single();

            Assert.Equal("?q=1&b=2", a.Href);
            Assert.Equal("<x> ä", a.Title);
        }

        /// <summary>
        /// A repeated attribute keeps its first value, as in a browser.
        /// </summary>
        [Fact]
        public void RepeatedAttribute_KeepsFirstValue()
        {
            Assert.Equal("<div id=\"a\">x</div>", RoundTrip("<div id=\"a\" ID=\"b\">x</div>"));
        }

        /// <summary>
        /// A parsed element carries none of the defaults its constructor sets.
        /// </summary>
        [Fact]
        public void ParsedScript_HasNoDefaultType()
        {
            var script = Parser.Parse("<script>x()</script>").OfType<HtmlElementScriptingScript>().Single();

            Assert.Equal(string.Empty, script.Type);
            Assert.Equal("x()", script.Code);
        }

        /// <summary>
        /// The text of a parsed title, style or meta is reachable through the typed properties.
        /// </summary>
        [Fact]
        public void ParsedMetadata_ExposesTypedProperties()
        {
            var nodes = Parser.Parse("<title>T &amp; U</title><style>p{}</style><meta charset=\"utf-8\"><meta name=\"robots\" content=\"none\">");

            Assert.Equal("T & U", nodes.OfType<HtmlElementMetadataTitle>().Single().Title);
            Assert.Equal("p{}", nodes.OfType<HtmlElementMetadataStyle>().Single().Code);
            Assert.Equal(new[] { "charset", "robots" }, nodes.OfType<HtmlElementMetadataMeta>().Select(x => x.Key));
            Assert.Equal(new[] { "utf-8", "none" }, nodes.OfType<HtmlElementMetadataMeta>().Select(x => x.Value));
        }

        /// <summary>
        /// A parsed meta element does not swallow the content that follows it.
        /// </summary>
        [Fact]
        public void ParsedMeta_IsVoid()
        {
            var nodes = Parser.Parse("<meta charset=\"utf-8\"><title>T</title>");

            Assert.Equal(2, nodes.Count);
            Assert.Empty(((HtmlElement)nodes[0]).Elements);
        }

        /// <summary>
        /// A parsed document writes its own head and body, not an additional empty pair.
        /// </summary>
        [Fact]
        public void ParsedDocument_HasOneHeadAndBody()
        {
            var html = Parser.ParseSingle("<html><head><title>T</title></head><body><p>x</p></body></html>").ToString();

            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<head"));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<body"));
            Assert.Contains("<title>T</title>", html);
            Assert.Contains("<p>x</p>", html);
        }

        /// <summary>
        /// A parsed document that left out head and body gains no empty ones.
        /// </summary>
        [Fact]
        public void ParsedDocument_WithoutHeadAndBody_StaysAsRead()
        {
            Assert.Equal("<html><p>x</p></html>", RoundTrip("<html><p>x</p></html>"));
        }

        /// <summary>
        /// A document built through the head and body properties is written as before.
        /// </summary>
        [Fact]
        public void BuiltDocument_WritesHeadAndBody()
        {
            var root = new HtmlElementRootHtml();
            root.Head.Title = "T";
            root.Body.Add(new HtmlElementTextContentP(new HtmlText("x")));

            Assert.Equal("<!DOCTYPE html><html><head><title>T</title></head><body><p>x</p></body></html>", root.Trim());
        }
    }
}
