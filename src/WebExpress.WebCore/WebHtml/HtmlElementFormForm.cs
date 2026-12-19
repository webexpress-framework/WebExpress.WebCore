using System.Collections.Generic;
using System.Text;

namespace WebExpress.WebCore.WebHtml
{
    /// <summary>
    /// Represents a form. Forms typically consist of a set of controls, the values of which are 
    /// transmitted to a server for further processing.
    /// </summary>
    public class HtmlElementFormForm : HtmlElement, IHtmlElementForm
    {
        /// <summary>
        /// Gets or sets the name of the form.
        /// </summary>
        public string Name
        {
            get => GetAttribute("name");
            set => SetAttribute("name", value);
        }

        /// <summary>
        /// Gets or sets the character encoding.
        /// </summary>
        public string AcceptCharset
        {
            get => GetAttribute("accept-charset");
            set => SetAttribute("accept-charset", value);
        }

        /// <summary>
        /// Gets or sets the character encoding.
        /// </summary>
        public TypeEnctype Enctype
        {
            get => TypeEnctypeExtensions.Convert(GetAttribute("enctype"));
            set => SetAttribute("enctype", value.Convert());
        }

        /// <summary>
        /// Gets or sets the method post or get.
        /// </summary>
        public string Method
        {
            get => GetAttribute("method");
            set => SetAttribute("method", value);
        }

        /// <summary>
        /// Gets or sets the uri.
        /// </summary>
        public string Action
        {
            get => GetAttribute("action");
            set => SetAttribute("action", value);
        }

        /// <summary>
        /// Gets or sets the target window.
        /// </summary>
        public string Target
        {
            get => GetAttribute("target");
            set => SetAttribute("target", value);
        }

        /// <summary>
        /// Gets the elements.
        /// </summary>
        public new IEnumerable<IHtmlNode> Elements => base.Elements;

        /// <summary>
        /// Gets or sets whether the browser may autofill the fields (on or off).
        /// </summary>
        public string Autocomplete
        {
            get => GetAttribute("autocomplete");
            set => SetAttribute("autocomplete", value);
        }

        /// <summary>
        /// Gets or sets whether the form is submitted without the constraint validation of the browser.
        /// </summary>
        public bool NoValidate
        {
            get => HasAttribute("novalidate");
            set => SetFlag("novalidate", value);
        }

        /// <summary>
        /// Gets or sets the relationship of the resource the form submits to.
        /// </summary>
        public string Rel
        {
            get => GetAttribute("rel");
            set => SetAttribute("rel", value);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        public HtmlElementFormForm()
            : base("form")
        {
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="text">The content of the html element.</param>
        public HtmlElementFormForm(string text)
            : this()
        {
            Add(new HtmlText(text));
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementFormForm(params IHtmlNode[] nodes)
            : this()
        {
            Add(nodes);
        }

        /// <summary>
        /// Initializes a new instance of the class.
        /// </summary>
        /// <param name="nodes">The content of the html element.</param>
        public HtmlElementFormForm(IEnumerable<IHtmlNode> nodes)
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
