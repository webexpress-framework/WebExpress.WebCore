using System;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Renders an HTML <c>&lt;img&gt;</c> element, which embeds an image in the page. The image source
    /// and presentation are set through properties such as <see cref="Src"/>, <see cref="Alt"/>,
    /// <see cref="Width"/>, and <see cref="Height"/>.
    /// </summary>
    public class HtmlElementMultimediaImg : HtmlElement, IHtmlElementMultimedia
    {
        /// <summary>
        /// Gets or sets the alternate text shown when the image cannot be displayed. An empty
        /// string is kept as <c>alt=""</c>, which marks the image as decorative; null removes it.
        /// </summary>
        public string Alt
        {
            get => GetAttribute("alt");
            set => SetAttributeAllowEmpty("alt", value);
        }

        /// <summary>
        /// Gets or sets the image uri.
        /// </summary>
        public string Src
        {
            get => GetAttribute("src");
            set => SetAttribute("src", value);
        }

        /// <summary>
        /// Gets or sets the width.
        /// </summary>
        public int Width
        {
            get => int.TryParse(GetAttribute("width"), out var width) ? width : 0;
            set => SetAttribute("width", value.ToString());
        }

        /// <summary>
        /// Gets or sets the width.
        /// </summary>
        public int Height
        {
            get => int.TryParse(GetAttribute("height"), out var height) ? height : 0;
            set => SetAttribute("height", value.ToString());
        }

        /// <summary>
        /// Gets or sets the candidate images with their widths or pixel densities, so the
        /// browser picks one that fits the screen.
        /// </summary>
        public string SrcSet
        {
            get => GetAttribute("srcset");
            set => SetAttribute("srcset", value);
        }

        /// <summary>
        /// Gets or sets the display sizes that select a candidate from <see cref="SrcSet"/>.
        /// </summary>
        public string Sizes
        {
            get => GetAttribute("sizes");
            set => SetAttribute("sizes", value);
        }

        /// <summary>
        /// Gets or sets when the image is loaded (eager or lazy).
        /// </summary>
        public string Loading
        {
            get => GetAttribute("loading");
            set => SetAttribute("loading", value);
        }

        /// <summary>
        /// Gets or sets whether the image is decoded before it is shown (sync, async or auto).
        /// </summary>
        public string Decoding
        {
            get => GetAttribute("decoding");
            set => SetAttribute("decoding", value);
        }

        /// <summary>
        /// Gets or sets the priority of the image fetch relative to other resources (high, low or auto).
        /// </summary>
        public string FetchPriority
        {
            get => GetAttribute("fetchpriority");
            set => SetAttribute("fetchpriority", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementMultimediaImg()
            : base("img", false)
        {
        }
    }
}
