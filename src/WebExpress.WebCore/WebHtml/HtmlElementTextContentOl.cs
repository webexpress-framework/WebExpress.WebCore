using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// The ul element describes a bulleted list, i.e. a list in which the order of the elements plays a role. 
    /// ol stands for ordered list.
    /// </summary>
    public class HtmlElementTextContentOl : HtmlElement, IHtmlElementTextContent
    {
        /// <summary>
        /// Gets the elements.
        /// </summary>
        public new IEnumerable<HtmlElementTextContentLi> Elements => base.Elements
            .Where(x => x is HtmlElementTextContentLi)
            .Select(x => x as HtmlElementTextContentLi);

        /// <summary>
        /// Gets or sets the number of the first item.
        /// </summary>
        public int? Start
        {
            get => GetIntAttribute("start");
            set => SetIntAttribute("start", value);
        }

        /// <summary>
        /// Gets or sets whether the items are numbered in descending order.
        /// </summary>
        public bool Reversed
        {
            get => HasAttribute("reversed");
            set => SetFlag("reversed", value);
        }

        /// <summary>
        /// Gets or sets the kind of numbering (1, a, A, i or I).
        /// </summary>
        public string Type
        {
            get => GetAttribute("type");
            set => SetAttribute("type", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementTextContentOl()
            : base("ol")
        {
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementTextContentOl(params HtmlElementTextContentLi[] nodes)
            : this()
        {
            Add(nodes);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementTextContentOl(IEnumerable<HtmlElementTextContentLi> nodes)
            : this()
        {
            Add(nodes);
        }

        /// <summary>
        /// Convert to a string using a StringBuilder.
        /// </summary>
        /// <param name="builder">The string builder.</param>
        /// <param name="deep">The call depth.</param>
        public override void ToString(StringBuilder builder, int deep)
        {
            base.ToString(builder, deep);
        }
    }
}
