using System.Windows.Data;
using System.Windows.Markup;
using VeyraUI.Presentation;

namespace VeyraUI.App;

/// <summary>XAML shortcut for a translated text: <c>Text="{loc:T NavOverview}"</c>. Re-evaluates when the language changes.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TExtension : MarkupExtension
{
    public TExtension() { }
    public TExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay };
        return binding.ProvideValue(serviceProvider);
    }
}
