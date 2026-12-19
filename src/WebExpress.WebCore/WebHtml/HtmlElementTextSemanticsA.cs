using System.Collections.Generic;
using System.Linq;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents a hyperlink that points to another resource.
    /// </summary>
    public class HtmlElementTextSemanticsA : HtmlElement, IHtmlElementTextSemantics
    {
        /// <summary>
        /// Gets the elements.
        /// </summary>
        public new IEnumerable<IHtmlNode> Elements => base.Elements;

        /// <summary>
        /// Gets or sets the text.
        /// </summary>
        public string Text
        {
            get => string.Join("", Elements.Where(x => x is HtmlText).Select(x => (x as HtmlText).Value));
            set { Clear(); Add(new HtmlText(value)); }
        }

        /// <summary>
        /// Gets or sets the destination uri.
        /// </summary>
        public string Href
        {
            get => GetAttribute("href");
            set => SetAttribute("href", value);
        }

        /// <summary>
        /// Gets or sets the target.
        /// </summary>
        public TypeTarget Target
        {
            get => TypeTargetExtensions.FromValue(GetAttribute("target"));
            set => SetAttribute("target", value.ToValue());
        }

        /// <summary>
        /// Gets or sets the file name under which the resource is saved instead of being
        /// navigated to; an empty string downloads it under its own name, null navigates.
        /// </summary>
        public string Download
        {
            get => GetAttributeOrFlag("download");
            set => SetAttributeOrFlag("download", value);
        }

        /// <summary>
        /// Gets or sets the relationship of the linked resource, such as noopener or nofollow.
        /// </summary>
        public string Rel
        {
            get => GetAttribute("rel");
            set => SetAttribute("rel", value);
        }

        /// <summary>
        /// Gets or sets the language of the linked resource.
        /// </summary>
        public string HrefLang
        {
            get => GetAttribute("hreflang");
            set => SetAttribute("hreflang", value);
        }

        /// <summary>
        /// Gets or sets the media type the linked resource is expected to have.
        /// </summary>
        public string Type
        {
            get => GetAttribute("type");
            set => SetAttribute("type", value);
        }

        /// <summary>
        /// Gets or sets how much of the referrer is sent when the link is followed.
        /// </summary>
        public string ReferrerPolicy
        {
            get => GetAttribute("referrerpolicy");
            set => SetAttribute("referrerpolicy", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementTextSemanticsA()
            : base("a")
        {

        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="text">The content of the html element.</param>
        public HtmlElementTextSemanticsA(string text)
            : this()
        {
            Text = text;
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementTextSemanticsA(params IHtmlNode[] nodes)
            : this()
        {
            Add(nodes);
        }
    }
}
