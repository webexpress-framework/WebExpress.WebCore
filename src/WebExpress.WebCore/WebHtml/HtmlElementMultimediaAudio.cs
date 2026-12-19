namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents a sound file or audio stream.
    /// </summary>
    public class HtmlElementMultimediaAudio : HtmlElement, IHtmlElementMultimedia
    {
        /// <summary>
        /// Gets or sets the audio URL.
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
        /// Gets or sets whether playback starts as soon as possible.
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
        /// Gets or sets how much is loaded before playback starts (none, metadata or auto).
        /// </summary>
        public string Preload
        {
            get => GetAttribute("preload");
            set => SetAttribute("preload", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementMultimediaAudio()
            : base("audio")
        {
        }
    }
}
