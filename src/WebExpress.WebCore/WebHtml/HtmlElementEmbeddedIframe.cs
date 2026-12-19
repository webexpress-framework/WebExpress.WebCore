using System.Collections.Generic;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents a frame that allows an html document to be embedded in the current 
    /// document in its own context.
    /// </summary>
    public class HtmlElementEmbeddedIframe : HtmlElement, IHtmlElementEmbedded
    {
        /// <summary>
        /// Gets the elements.
        /// </summary>
        public new IEnumerable<IHtmlNode> Elements => base.Elements;

        /// <summary>
        /// Gets or sets the url of the embedded page.
        /// </summary>
        public string Src
        {
            get => GetAttribute("src");
            set => SetAttribute("src", value);
        }

        /// <summary>
        /// Gets or sets the markup of the embedded page; it takes precedence over the source url.
        /// </summary>
        public string SrcDoc
        {
            get => GetAttribute("srcdoc");
            set => SetAttribute("srcdoc", value);
        }

        /// <summary>
        /// Gets or sets the name links and forms address the frame by.
        /// </summary>
        public string Name
        {
            get => GetAttribute("name");
            set => SetAttribute("name", value);
        }

        /// <summary>
        /// Gets or sets the restrictions of the embedded page. An empty string is the strictest
        /// sandbox, so it is written as a valueless attribute rather than removed.
        /// </summary>
        public string Sandbox
        {
            get => GetAttributeOrFlag("sandbox");
            set => SetAttributeOrFlag("sandbox", value);
        }

        /// <summary>
        /// Gets or sets the permission policy of the embedded page, such as fullscreen or camera.
        /// </summary>
        public string Allow
        {
            get => GetAttribute("allow");
            set => SetAttribute("allow", value);
        }

        /// <summary>
        /// Gets or sets when the frame is loaded (eager or lazy).
        /// </summary>
        public string Loading
        {
            get => GetAttribute("loading");
            set => SetAttribute("loading", value);
        }

        /// <summary>
        /// Gets or sets how much of the referrer is sent when the frame is loaded.
        /// </summary>
        public string ReferrerPolicy
        {
            get => GetAttribute("referrerpolicy");
            set => SetAttribute("referrerpolicy", value);
        }

        /// <summary>
        /// Gets or sets the width in css pixels.
        /// </summary>
        public string Width
        {
            get => GetAttribute("width");
            set => SetAttribute("width", value);
        }

        /// <summary>
        /// Gets or sets the height in css pixels.
        /// </summary>
        public string Height
        {
            get => GetAttribute("height");
            set => SetAttribute("height", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementEmbeddedIframe()
            : base("iframe")
        {

        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementEmbeddedIframe(params IHtmlNode[] nodes)
            : this()
        {
            Add(nodes);
        }
    }
}
