namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents the place inside the button of a customizable select where the browser
    /// shows a copy of the content of the option that is currently selected.
    /// </summary>
    public class HtmlElementFormSelectedcontent : HtmlElement, IHtmlElementForm
    {
        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementFormSelectedcontent()
            : base("selectedcontent")
        {
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementFormSelectedcontent(params IHtmlNode[] nodes)
            : this()
        {
            Add(nodes);
        }
    }
}
