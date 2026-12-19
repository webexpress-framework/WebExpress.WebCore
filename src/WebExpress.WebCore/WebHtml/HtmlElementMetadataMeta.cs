using System;
using System.Linq;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Used to define metadata that cannot be defined with any other HTML element.
    /// </summary>
    /// <remarks>
    /// Only charset carries its value directly; every other declaration is addressed by name
    /// and holds its value in content. Writing them all as a single attribute produced markup a
    /// browser has no rule for and silently dropped - which is how the viewport declaration came
    /// to have no effect on small screens. <see cref="Key"/> and <see cref="Value"/> are therefore
    /// kept as the real attributes, so that a meta element read by the parser, which knows
    /// nothing of a key, is written back exactly as it was read.
    /// </remarks>
    public class HtmlElementMetadataMeta : HtmlElement, IHtmlElementMetadata
    {
        /// <summary>
        /// The keys that name a meta declaration in their own right. Everything
        /// else is a named declaration and belongs in a name/content pair.
        /// </summary>
        private static readonly string[] _standaloneKeys = ["charset"];

        /// <summary>
        /// Gets or sets the name of the declaration: charset, or the name of a name/content pair.
        /// </summary>
        public string Key
        {
            get => StandaloneKey ?? (HasAttribute("name") ? GetAttribute("name") : null);
            set
            {
                var current = Value;

                RemoveAttribute("name");
                RemoveAttribute("content");

                foreach (var key in _standaloneKeys)
                {
                    RemoveAttribute(key);
                }

                if (IsStandalone(value))
                {
                    SetAttributeAllowEmpty(value.ToLowerInvariant(), current ?? string.Empty);
                }
                else
                {
                    SetAttribute("name", value);
                    SetAttributeAllowEmpty("content", HasAttribute("name") ? current : null);
                }
            }
        }

        /// <summary>
        /// Gets or sets the value of the declaration.
        /// </summary>
        public string Value
        {
            get => StandaloneKey is { } key ? GetAttribute(key) : GetAttribute("content");
            set => SetAttributeAllowEmpty(StandaloneKey ?? "content", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementMetadataMeta()
            : base("meta", false)
        {
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementMetadataMeta(string key)
            : this(key, string.Empty)
        {
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementMetadataMeta(string key, string value)
            : this()
        {
            Key = key;
            Value = value ?? string.Empty;
        }

        /// <summary>
        /// Gets the standalone key the element carries, or null for a name/content pair.
        /// </summary>
        private string StandaloneKey => _standaloneKeys.FirstOrDefault(HasAttribute);

        /// <summary>
        /// Determines whether a key names a declaration in its own right.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns>True for charset; otherwise, false.</returns>
        private static bool IsStandalone(string key)
        {
            return Array.Exists(_standaloneKeys, x => x.Equals(key, StringComparison.OrdinalIgnoreCase));
        }
    }
}
