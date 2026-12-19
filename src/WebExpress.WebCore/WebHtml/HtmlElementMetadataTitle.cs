using System.Linq;
using System.Text;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents the title of a document that appears in the browser's title bar in the 
    /// tab of that page. May contain text only. Any tags contained are not interpreted.
    /// </summary>
    public class HtmlElementMetadataTitle : HtmlElement, IHtmlElementMetadata
    {
        private string _title;

        /// <summary>
        /// Gets or sets the title text. It hides the global title attribute, which has no
        /// meaning on the title element. A title read by the parser holds its text as a child
        /// node, which is returned while no title has been set.
        /// </summary>
        public new string Title
        {
            get => _title ?? (Elements.Any() ? string.Concat(Elements.OfType<HtmlText>().Select(x => x.Value)) : null);
            set => _title = value;
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementMetadataTitle()
            : base("title")
        {
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="title">The title.</param>
        public HtmlElementMetadataTitle(string title)
            : this()
        {
            Title = title;
        }

        /// <summary>
        /// Convert to a string using a StringBuilder.
        /// </summary>
        /// <param name="builder">The string builder.</param>
        /// <param name="deep">The call depth.</param>
        public override void ToString(StringBuilder builder, int deep)
        {
            if (!Inline)
            {
                builder.AppendLine();
                builder.Append(string.Empty.PadRight(deep));
            }

            builder.Append("<");
            builder.Append(ElementName);
            WriteAttributes(builder);
            builder.Append(">");

            // the title is text - a page names itself after a record a user named - so it is
            // encoded; written verbatim, a "</title><script>" in it was markup
            HtmlText.Encode(builder, Title);

            builder.Append("</");
            builder.Append(ElementName);
            builder.Append(">");
        }
    }
}
