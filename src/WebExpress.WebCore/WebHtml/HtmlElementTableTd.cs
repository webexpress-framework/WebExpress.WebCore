namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents a single table cell.
    /// </summary>
    public class HtmlElementTableTd : HtmlElement, IHtmlElementTable
    {
        /// <summary>
        /// Gets or sets the number of columns the cell spans.
        /// </summary>
        public int? ColSpan
        {
            get => GetIntAttribute("colspan");
            set => SetIntAttribute("colspan", value);
        }

        /// <summary>
        /// Gets or sets the number of rows the cell spans.
        /// </summary>
        public int? RowSpan
        {
            get => GetIntAttribute("rowspan");
            set => SetIntAttribute("rowspan", value);
        }

        /// <summary>
        /// Gets or sets the ids of the header cells that describe the cell, for tables too
        /// irregular for screen readers to work out on their own.
        /// </summary>
        public string Headers
        {
            get => GetAttribute("headers");
            set => SetAttribute("headers", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementTableTd()
            : base("td")
        {
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementTableTd(params IHtmlNode[] nodes)
            : this()
        {
            Add(nodes);
        }
    }
}
