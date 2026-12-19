namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Allows authors to specify alternative media resources (e.g., different audio or video 
    /// formats) for media elements such as video or audio.
    /// </summary>
    public class HtmlElementEmbeddedSource : HtmlElement, IHtmlElementEmbedded
    {
        /// <summary>
        /// Gets or sets the url of the media resource.
        /// </summary>
        public string Src
        {
            get => GetAttribute("src");
            set => SetAttribute("src", value);
        }

        /// <summary>
        /// Gets or sets the candidate images of a picture source.
        /// </summary>
        public string SrcSet
        {
            get => GetAttribute("srcset");
            set => SetAttribute("srcset", value);
        }

        /// <summary>
        /// Gets or sets the display sizes that select a candidate from the source set.
        /// </summary>
        public string Sizes
        {
            get => GetAttribute("sizes");
            set => SetAttribute("sizes", value);
        }

        /// <summary>
        /// Gets or sets the media query under which the source is used.
        /// </summary>
        public string Media
        {
            get => GetAttribute("media");
            set => SetAttribute("media", value);
        }

        /// <summary>
        /// Gets or sets the media type, so a browser skips a source it cannot play without loading it.
        /// </summary>
        public string Type
        {
            get => GetAttribute("type");
            set => SetAttribute("type", value);
        }

        /// <summary>
        /// Gets or sets the intrinsic width of a picture source.
        /// </summary>
        public int? Width
        {
            get => GetIntAttribute("width");
            set => SetIntAttribute("width", value);
        }

        /// <summary>
        /// Gets or sets the intrinsic height of a picture source.
        /// </summary>
        public int? Height
        {
            get => GetIntAttribute("height");
            set => SetIntAttribute("height", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementEmbeddedSource()
            : base("source", false)
        {
        }
    }
}
