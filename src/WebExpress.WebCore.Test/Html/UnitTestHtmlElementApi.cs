using System;
using WebExpress.WebCore.WebHtml;

namespace WebExpress.WebCore.Test.Html
{
    /// <summary>
    /// Tests of the element api that pins down the corrections of the html review: typed
    /// attributes, empty values, case-insensitive names, the node constructor and the
    /// whitespace of pre-formatted content.
    /// </summary>
    public class UnitTestHtmlElementApi
    {
        /// <summary>
        /// The generic constructor keeps every node and attribute, not only a few concrete classes.
        /// </summary>
        [Fact]
        public void Constructor_KeepsEveryNodeKind()
        {
            var html = new HtmlElement("div", true,
                new HtmlAttributeNoneValue("hidden"),
                new HtmlRaw("<raw/>"),
                new HtmlComment("c"),
                new HtmlNbsp(),
                new HtmlList(new HtmlText("l")),
                new HtmlText("t"));

            var markup = html.ToString();

            Assert.Contains("<div hidden>", markup);
            Assert.Contains("<raw/>", markup);
            Assert.Contains("<!--", markup);
            Assert.Contains("&nbsp;", markup);
            Assert.Contains("l", markup);
            Assert.Contains("t", markup);
        }

        /// <summary>
        /// Attribute names are found regardless of their case.
        /// </summary>
        [Fact]
        public void AttributeLookup_IgnoresCase()
        {
            var html = new HtmlElementTextContentDiv();
            html.AddUserAttribute("DATA-X", "1");

            Assert.True(html.HasUserAttribute("data-x"));
            Assert.Equal("1", html.GetUserAttribute("data-x"));

            html.AddUserAttribute("data-x", "2");
            html.RemoveUserAttribute("Data-X");

            Assert.False(html.HasUserAttribute("data-x"));
        }

        /// <summary>
        /// A blank class or user attribute still removes the attribute, so controls that clear a
        /// property leave nothing behind.
        /// </summary>
        [Fact]
        public void BlankValue_RemovesOrdinaryAttribute()
        {
            var html = new HtmlElementTextContentDiv() { Class = "a" };
            html.Class = "";
            html.AddUserAttribute("data-required", "");

            Assert.Equal("<div></div>", html.Trim());
        }

        /// <summary>
        /// An empty alt marks a decorative image and is kept; null removes it.
        /// </summary>
        [Fact]
        public void ImgAlt_KeepsEmptyValue()
        {
            var img = new HtmlElementMultimediaImg() { Src = "a.png", Alt = "" };

            Assert.Equal("<img src=\"a.png\" alt=\"\">", img.Trim());

            img.Alt = null;

            Assert.Equal("<img src=\"a.png\">", img.Trim());
        }

        /// <summary>
        /// An empty option value submits nothing instead of the label, so it is kept.
        /// </summary>
        [Fact]
        public void OptionValue_KeepsEmptyValue()
        {
            var option = new HtmlElementFormOption() { Value = "", Text = "All" };

            Assert.Equal("<option value=\"\">All</option>", option.Trim());
        }

        /// <summary>
        /// Readonly and multiple are boolean attributes like disabled and required.
        /// </summary>
        [Fact]
        public void InputReadonlyAndMultiple_AreBoolean()
        {
            var input = new HtmlElementFieldInput() { Type = "file", Readonly = true, Multiple = true };

            Assert.Equal("<input type=\"file\" readonly multiple>", input.Trim());
            Assert.True(input.Readonly);

            input.Readonly = false;
            input.Multiple = false;

            Assert.Equal("<input type=\"file\">", input.Trim());
        }

        /// <summary>
        /// The global attributes are typed on every element.
        /// </summary>
        [Fact]
        public void GlobalAttributes_AreTyped()
        {
            var html = new HtmlElementTextContentP()
            {
                Lang = "de",
                Dir = "rtl",
                Title = "t",
                Hidden = true,
                Inert = true,
                TabIndex = -1,
                ContentEditable = "true",
                Draggable = false,
                Translate = false,
                SpellCheck = true
            };

            Assert.Equal("<p lang=\"de\" dir=\"rtl\" title=\"t\" hidden inert tabindex=\"-1\" contenteditable=\"true\" draggable=\"false\" translate=\"no\" spellcheck=\"true\"></p>", html.Trim());
            Assert.Equal(-1, html.TabIndex);
            Assert.False(html.Draggable);
            Assert.False(html.Translate);
            Assert.True(html.SpellCheck);

            html.Draggable = null;
            html.TabIndex = null;

            Assert.Null(html.Draggable);
            Assert.DoesNotContain("draggable", html.ToString());
            Assert.DoesNotContain("tabindex", html.ToString());
        }

        /// <summary>
        /// Spanning cells are typed as numbers.
        /// </summary>
        [Fact]
        public void TableCellSpans_AreTyped()
        {
            var td = new HtmlElementTableTd() { ColSpan = 2, RowSpan = 3, Headers = "h1" };
            var th = new HtmlElementTableTh() { Scope = "col" };

            Assert.Equal("<td colspan=\"2\" rowspan=\"3\" headers=\"h1\"></td>", td.Trim());
            Assert.Equal("<th scope=\"col\"></th>", th.Trim());
            Assert.Equal(2, td.ColSpan);
        }

        /// <summary>
        /// The element specific attributes of the review are typed.
        /// </summary>
        [Fact]
        public void ElementAttributes_AreTyped()
        {
            Assert.Equal("<a rel=\"noopener\" hreflang=\"de\" type=\"text/html\" referrerpolicy=\"no-referrer\"></a>",
                new HtmlElementTextSemanticsA() { Rel = "noopener", HrefLang = "de", Type = "text/html", ReferrerPolicy = "no-referrer" }.Trim());
            Assert.Equal("<img srcset=\"a.png 1x\" sizes=\"50vw\" loading=\"lazy\" decoding=\"async\" fetchpriority=\"high\">",
                new HtmlElementMultimediaImg() { SrcSet = "a.png 1x", Sizes = "50vw", Loading = "lazy", Decoding = "async", FetchPriority = "high" }.Trim());
            Assert.Equal("<video controls autoplay muted loop poster=\"p.png\" preload=\"none\"></video>",
                new HtmlElementMultimediaVideo() { Controls = true, Autoplay = true, Muted = true, Loop = true, Poster = "p.png", Preload = "none" }.Trim());
            Assert.Equal("<ol start=\"3\" reversed type=\"a\"></ol>",
                new HtmlElementTextContentOl() { Start = 3, Reversed = true, Type = "a" }.Trim());
            Assert.Equal("<li value=\"7\"></li>",
                new HtmlElementTextContentLi() { Value = 7 }.Trim());
            Assert.Equal("<details open name=\"g\"></details>",
                new HtmlElementInteractiveDetails() { Open = true, Name = "g" }.Trim());
            Assert.Equal("<time datetime=\"2026-12-19\"></time>",
                new HtmlElementTextSemanticsTime() { DateTime = "2026-12-19" }.Trim());
            Assert.Equal("<select multiple required autocomplete=\"off\"></select>",
                new HtmlElementFieldSelect() { Multiple = true, Required = true, Autocomplete = "off" }.Trim());
            Assert.Equal("<form autocomplete=\"off\" novalidate></form>",
                new HtmlElementFormForm() { Autocomplete = "off", NoValidate = true }.Trim());
            Assert.Equal("<source src=\"a.mp4\" type=\"video/mp4\" media=\"(min-width: 600px)\">",
                new HtmlElementEmbeddedSource() { Src = "a.mp4", Type = "video/mp4", Media = "(min-width: 600px)" }.Trim());
        }

        /// <summary>
        /// Script attributes for loading and integrity are typed.
        /// </summary>
        [Fact]
        public void ScriptAttributes_AreTyped()
        {
            var script = new HtmlElementScriptingScript() { Src = "a.js", Async = true, NoModule = true, Integrity = "sha384-x", CrossOrigin = "anonymous", Trusted = false };
            var markup = script.ToString();

            Assert.Contains(" async", markup);
            Assert.Contains(" nomodule", markup);
            Assert.Contains("integrity=\"sha384-x\"", markup);
            Assert.Contains("crossorigin=\"anonymous\"", markup);
        }

        /// <summary>
        /// An empty download or sandbox is the bare attribute, which means something of its own.
        /// </summary>
        [Fact]
        public void BareAttributes_ForEmptyValue()
        {
            var a = new HtmlElementTextSemanticsA() { Href = "f.pdf", Download = "" };
            var iframe = new HtmlElementEmbeddedIframe() { Src = "a.html", Sandbox = "" };

            Assert.Equal("<a href=\"f.pdf\" download></a>", a.Trim());
            Assert.Equal(string.Empty, a.Download);
            Assert.Equal("<iframe src=\"a.html\" sandbox></iframe>", iframe.Trim());

            a.Download = "report.pdf";
            iframe.Sandbox = null;

            Assert.Equal("<a href=\"f.pdf\" download=\"report.pdf\"></a>", a.Trim());
            Assert.Null(iframe.Sandbox);
        }

        /// <summary>
        /// Reading the target of a link no longer throws for a missing or a keyword target.
        /// </summary>
        [Theory]
        [InlineData(null, TypeTarget.None)]
        [InlineData("_blank", TypeTarget.Blank)]
        [InlineData("_TOP", TypeTarget.Top)]
        [InlineData("frame1", TypeTarget.Framename)]
        public void LinkTarget_IsRead(string target, TypeTarget expected)
        {
            var a = new HtmlElementTextSemanticsA();
            a.AddUserAttribute("target", target);

            Assert.Equal(expected, a.Target);
        }

        /// <summary>
        /// The text constructors of form and datalist keep their text.
        /// </summary>
        [Fact]
        public void TextConstructors_KeepText()
        {
            Assert.Equal("<form>a &lt;b&gt;</form>", new HtmlElementFormForm("a <b>").Trim());
            Assert.Equal("<datalist>a</datalist>", new HtmlElementFormDatalist("a").Trim());
        }

        /// <summary>
        /// No indentation is written inside pre or textarea, where every blank is content.
        /// </summary>
        [Fact]
        public void Pre_GetsNoIndentation()
        {
            var pre = new HtmlElementTextContentPre(new HtmlElementTextSemanticsCode(new HtmlText("x\n y")), new HtmlElementTextSemanticsB(new HtmlText("z")));
            var div = new HtmlElementTextContentDiv(pre);

            Assert.Contains("<pre><code>x\n y</code><b>z</b></pre>", div.ToString());
            // pretty printing goes on outside the pre
            Assert.Contains(Environment.NewLine + "</div>", div.ToString());
        }

        /// <summary>
        /// A meta element keeps attributes set besides its key and value.
        /// </summary>
        [Fact]
        public void Meta_KeepsFurtherAttributes()
        {
            var meta = new HtmlElementMetadataMeta("theme-color", "#fff");
            meta.AddUserAttribute("media", "(prefers-color-scheme: light)");

            Assert.Equal("<meta name=\"theme-color\" content=\"#fff\" media=\"(prefers-color-scheme: light)\">", meta.Trim());
            Assert.Equal("theme-color", meta.Key);
            Assert.Equal("#fff", meta.Value);
        }

        /// <summary>
        /// A style element writes its attributes.
        /// </summary>
        [Fact]
        public void Style_WritesAttributes()
        {
            var style = new HtmlElementMetadataStyle("p{}");
            style.AddUserAttribute("media", "print");

            Assert.Equal("<style media=\"print\">p{}</style>", style.Trim());
        }
    }
}
