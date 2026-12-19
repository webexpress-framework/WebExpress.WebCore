using System.Linq;
using System.Text;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents an internal css stylesheet.
    /// </summary>
    public class HtmlElementMetadataStyle : HtmlElement, IHtmlElementMetadata
    {
        private string _code;

        /// <summary>
        /// Gets or sets the style sheet. A style element read by the parser holds its sheet as
        /// raw child nodes, which are returned while no code has been set.
        /// </summary>
        public string Code
        {
            get => _code ?? (Elements.Any() ? string.Concat(Elements.Select(RawText)) : null);
            set => _code = value;
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementMetadataStyle()
            : base("style")
        {
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="code">The text.</param>
        public HtmlElementMetadataStyle(string code)
            : this()
        {
            Code = code;
        }

        /// <summary>
        /// Convert to a string using a StringBuilder.
        /// </summary>
        /// <param name="builder">The string builder.</param>
        /// <param name="deep">The call depth.</param>
        public override void ToString(StringBuilder builder, int deep)
        {
            var code = Code;

            if (Inline)
            {
                // written as read, so that a parsed sheet comes back unchanged
                builder.Append("<");
                builder.Append(ElementName);
                WriteAttributes(builder);
                builder.Append(">");
                builder.Append(code);
                builder.Append("</");
                builder.Append(ElementName);
                builder.Append(">");

                return;
            }

            builder.Append(string.Empty.PadRight(deep));
            builder.Append("<");
            builder.Append(ElementName);
            WriteAttributes(builder);
            builder.Append(">");

            if (!string.IsNullOrWhiteSpace(code))
            {
                builder.Append("\n");
                builder.Append(code);
                builder.Append("\n");
            }
            builder.Append(string.Empty.PadRight(deep));
            builder.Append("</");
            builder.Append(ElementName);
            builder.Append(">");
            builder.Append("\n");
        }

        /// <summary>
        /// Returns the sheet text a child node carries. The parser stores the content of a
        /// style element as raw text, since css is no html and must not be decoded. A text
        /// node is left out: css cannot be entity-encoded, so a text value written verbatim
        /// could close the element with "&lt;/style&gt;".
        /// </summary>
        /// <param name="node">The child node.</param>
        /// <returns>The text of the node.</returns>
        private static string RawText(IHtmlNode node)
        {
            return node is HtmlRaw raw ? raw.Html : string.Empty;
        }
    }
}
