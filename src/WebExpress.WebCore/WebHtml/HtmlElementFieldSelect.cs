using System.Collections.Generic;
using System.Text;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents a control that can be used to select from a range of options.
    /// </summary>
    /// <code>
    /// <select name="top5" size="2">
    ///  <option>Michael Jackson</option>
    ///  <option selected="">Tom Waits</option>
    /// </select>
    /// </code>
    public class HtmlElementFieldSelect : HtmlElement, IHtmlElementFormItem
    {
        /// <summary>
        /// Gets the elements.
        /// </summary>
        public new IEnumerable<IHtmlNode> Elements => base.Elements;

        /// <summary>
        /// Gets or sets the name of the input field.
        /// </summary>
        public string Name
        {
            get => GetAttribute("name");
            set => SetAttribute("name", value);
        }

        /// <summary>
        /// Gets or sets the number of options of the selection list that are visible at the same time.
        /// </summary>
        public string Size
        {
            get => GetAttribute("size");
            set => SetAttribute("size", value);
        }

        /// <summary>
        /// Gets or sets the identification name of the form element to which it is associated.
        /// </summary>
        public string Form
        {
            get => GetAttribute("form");
            set => SetAttribute("form", value);
        }

        /// <summary>
        /// Gets or sets a value indicating whether the input field is disabled.
        /// </summary>
        public bool Disabled
        {
            get => HasAttribute("disabled");
            set { if (value) { SetAttribute("disabled"); } else { RemoveAttribute("disabled"); } }
        }

        /// <summary>
        /// Gets or sets the OnChange attribute.
        /// </summary>
        public string OnChange
        {
            get => GetAttribute("onchange");
            set => SetAttribute("onchange", value);
        }

        /// <summary>
        /// Gets or sets whether more than one option can be selected.
        /// </summary>
        public bool Multiple
        {
            get => HasAttribute("multiple");
            set => SetFlag("multiple", value);
        }

        /// <summary>
        /// Gets or sets whether an option must be selected before the form can be submitted.
        /// </summary>
        public bool Required
        {
            get => HasAttribute("required");
            set => SetFlag("required", value);
        }

        /// <summary>
        /// Gets or sets the autofill hint.
        /// </summary>
        public string Autocomplete
        {
            get => GetAttribute("autocomplete");
            set => SetAttribute("autocomplete", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementFieldSelect()
            : base("select")
        {

        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementFieldSelect(params IHtmlNode[] nodes)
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
            base.ToString(builder, deep);
        }
    }
}
