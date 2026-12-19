using System.Linq;
using System.Text;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents the root node of an html or xhtml document. All other elements must 
    /// be descendants of this element.
    /// </summary>
    public class HtmlElementRootHtml : HtmlElement, IHtmlElementRoot
    {
        /// <summary>
        /// Gets or sets the head.
        /// </summary>
        public HtmlElementMetadataHead Head { get; private set; }

        /// <summary>
        /// Gets or sets the body.
        /// </summary>
        public HtmlElementSectionBody Body { get; private set; }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementRootHtml()
            : base("html")
        {
            Head = new HtmlElementMetadataHead();
            Body = new HtmlElementSectionBody();
        }

        /// <summary>
        /// Convert to a string using a StringBuilder. Renders the opening tag
        /// together with any attributes added through
        /// <c>AddUserAttribute</c> / class / style / data-bs-theme, then
        /// emits the head, body and closing tag.
        /// </summary>
        /// <remarks>
        /// A page fills <see cref="Head"/> and <see cref="Body"/>; a document read by the parser
        /// brings its content as children instead. Once there are children, they are the
        /// document and are written as they are, so a parsed document neither loses its content
        /// nor gains a second, empty head and body.
        /// </remarks>
        /// <param name="builder">The string builder.</param>
        /// <param name="deep">The call depth.</param>
        public override void ToString(StringBuilder builder, int deep)
        {
            builder.Append('<');
            builder.Append(ElementName);
            WriteAttributes(builder);
            builder.Append('>');

            if (Elements.Any())
            {
                foreach (var v in Elements.Where(x => x is not null))
                {
                    v.ToString(builder, deep + 1);
                }
            }
            else
            {
                Head.ToString(builder, deep + 1);
                Body.ToString(builder, deep + 1);
            }

            if (!Inline)
            {
                builder.AppendLine();
            }

            builder.Append("</");
            builder.Append(ElementName);
            builder.Append(">");

            if (!Inline)
            {
                builder.Append("\n");
            }
        }

        /// <summary>
        /// Convert to string.
        /// </summary>
        /// <returns>The object as a string.</returns>
        public override string ToString()
        {
            var builder = new StringBuilder();
            builder.AppendLine("<!DOCTYPE html>");
            ToString(builder, 0);

            return builder.ToString();
        }
    }
}
