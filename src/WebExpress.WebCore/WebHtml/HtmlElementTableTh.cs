namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents a table cell with a label.
    /// </summary>
    public class HtmlElementTableTh : HtmlElement, IHtmlElementTable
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
        /// Gets or sets the ids of the header cells that describe the cell.
        /// </summary>
        public string Headers
        {
            get => GetAttribute("headers");
            set => SetAttribute("headers", value);
        }

        /// <summary>
        /// Gets or sets the cells the header applies to (row, col, rowgroup or colgroup).
        /// </summary>
        public string Scope
        {
            get => GetAttribute("scope");
            set => SetAttribute("scope", value);
        }

        /// <summary>
        /// Gets or sets a short form of the header that screen readers announce with each cell.
        /// </summary>
        public string Abbr
        {
            get => GetAttribute("abbr");
            set => SetAttribute("abbr", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementTableTh()
            : base("th")
        {
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementTableTh(params IHtmlNode[] nodes)
            : this()
        {
            Add(nodes);
        }
    }
}
