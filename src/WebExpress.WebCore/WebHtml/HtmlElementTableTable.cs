using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents a table, i.e. data with more than one dimension.
    /// </summary>
    /// <remarks>
    /// A table is built either through <see cref="Columns"/> and <see cref="Rows"/>, which are
    /// wrapped into a thead and a tbody, or through its children, as the parser does with the
    /// sections it reads. Both are written, the columns and rows first, so that neither way of
    /// building it loses content.
    /// </remarks>
    public class HtmlElementTableTable : HtmlElement, IHtmlElementTable
    {
        /// <summary>
        /// Gets or sets the columns.
        /// </summary>
        public HtmlElementTableTr Columns { get; set; }

        /// <summary>
        /// Gets or sets the rows.
        /// </summary>
        public List<HtmlElementTableTr> Rows { get; private set; }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementTableTable()
            : base("table")
        {
            Columns = new HtmlElementTableTr();
            Rows = new List<HtmlElementTableTr>();
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementTableTable(params IHtmlNode[] nodes)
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
            ToPreString(builder, deep);

            var count = builder.Length;

            if (Columns?.Elements.Any() == true)
            {
                new HtmlElementTableThead(Columns) { Inline = Inline }.ToString(builder, deep + 1);
            }

            if (Rows.Count > 0)
            {
                new HtmlElementTableTbody([.. Rows]) { Inline = Inline }.ToString(builder, deep + 1);
            }

            foreach (var v in Elements.Where(x => x is not null))
            {
                v.ToString(builder, deep + 1);
            }

            ToPostString(builder, deep, builder.Length > count);
        }
    }
}
