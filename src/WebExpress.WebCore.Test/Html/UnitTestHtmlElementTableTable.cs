using WebExpress.WebCore.WebHtml;

namespace WebExpress.WebCore.Test.Html
{
    /// <summary>
    /// Unit tests for the HtmlElementTableTable class.
    /// </summary>
    public class UnitTestHtmlElementTableTable
    {
        /// <summary>
        /// Tests an empty tag.
        /// </summary>
        [Fact]
        public void Empty()
        {
            // act
            var html = new HtmlElementTableTable();

            Assert.Equal(@"<table></table>", html.Trim());
        }

        /// <summary>
        /// Columns and rows are wrapped into a thead and a tbody.
        /// </summary>
        [Fact]
        public void ColumnsAndRows()
        {
            // act
            var html = new HtmlElementTableTable();
            html.Columns.Add(new HtmlElementTableTh(new HtmlText("h")));
            html.Rows.Add(new HtmlElementTableTr(new HtmlElementTableTd(new HtmlText("c"))));

            Assert.Equal(@"<table><thead><tr><th>h</th></tr></thead><tbody><tr><td>c</td></tr></tbody></table>", html.Trim());
        }

        /// <summary>
        /// Sections added as children are written after the columns and rows, so a table built
        /// either way keeps all its content.
        /// </summary>
        [Fact]
        public void ChildrenAfterRows()
        {
            // act
            var html = new HtmlElementTableTable(new HtmlElementTableTfoot(new HtmlElementTableTr(new HtmlElementTableTd(new HtmlText("f")))));
            html.Rows.Add(new HtmlElementTableTr(new HtmlElementTableTd(new HtmlText("c"))));

            Assert.Equal(@"<table><tbody><tr><td>c</td></tr></tbody><tfoot><tr><td>f</td></tr></tfoot></table>", html.Trim());
        }
    }
}
