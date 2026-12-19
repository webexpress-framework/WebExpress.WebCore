namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents a video file and its audio files, as well as the controls needed to play it.
    /// </summary>
    public class HtmlElementMultimediaVideo : HtmlElement, IHtmlElementMultimedia
    {
        /// <summary>
        /// Gets or sets the video uri.
        /// </summary>
        public string Src
        {
            get => GetAttribute("src");
            set => SetAttribute("src", value);
        }

        /// <summary>
        /// Gets or sets whether the browser shows its playback controls.
        /// </summary>
        public bool Controls
        {
            get => HasAttribute("controls");
            set => SetFlag("controls", value);
        }

        /// <summary>
        /// Gets or sets whether playback starts as soon as possible; browsers allow it only muted.
        /// </summary>
        public bool Autoplay
        {
            get => HasAttribute("autoplay");
            set => SetFlag("autoplay", value);
        }

        /// <summary>
        /// Gets or sets whether the audio is muted initially.
        /// </summary>
        public bool Muted
        {
            get => HasAttribute("muted");
            set => SetFlag("muted", value);
        }

        /// <summary>
        /// Gets or sets whether playback starts over at the end.
        /// </summary>
        public bool Loop
        {
            get => HasAttribute("loop");
            set => SetFlag("loop", value);
        }

        /// <summary>
        /// Gets or sets the image shown until playback starts.
        /// </summary>
        public string Poster
        {
            get => GetAttribute("poster");
            set => SetAttribute("poster", value);
        }

        /// <summary>
        /// Gets or sets how much is loaded before playback starts (none, metadata or auto).
        /// </summary>
        public string Preload
        {
            get => GetAttribute("preload");
            set => SetAttribute("preload", value);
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
        public HtmlElementMultimediaVideo()
            : base("video")
        {

        }
    }
}
