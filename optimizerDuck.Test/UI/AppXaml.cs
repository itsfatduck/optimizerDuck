using System.IO;
using System.IO.Packaging;
using System.Xml.Linq;

namespace optimizerDuck.Test.UI;

internal static class AppXaml
{
    public static XElement Load(string path)
    {
        _ = PackUriHelper.UriSchemePack;
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "optimizerDuck.slnx")))
            root = root.Parent ?? throw new DirectoryNotFoundException("optimizerDuck.slnx");

        return XElement.Load(Path.Combine(root.FullName, "optimizerDuck", path));
    }

    // Scope app resources to the view. A process-wide Application would own one test's STA.
    public static void AddResources(XElement view, params string[] styles)
    {
        var app = Load("App.xaml");
        var resources = app.Elements(app.Name.Namespace + "Application.Resources").Single();
        resources.Name = view.Name.Namespace + (view.Name.LocalName + ".Resources");
        foreach (var source in resources.Descendants().Attributes("Source"))
            source.Value = source.Value.Replace(
                "pack://application:,,,/UI/",
                "pack://application:,,,/optimizerDuck;component/UI/"
            );
        if (styles.Length > 0)
            AddStyles(resources.Elements().Single(), styles);
        view.AddFirst(resources);
    }

    private static void AddStyles(XElement dictionary, string[] styles)
    {
        // Without Application resources, the base styles must be in scope at parse time.
        var source = Load("UI/Styles/FluentDesign.xaml");
        var ui = source.GetNamespaceOfPrefix("ui")!;
        var key = source.GetNamespaceOfPrefix("x")! + "Key";
        var merged = dictionary.Element(
            source.Name.Namespace + "ResourceDictionary.MergedDictionaries"
        )!;
        var controls = merged.Element(ui + "ControlsDictionary")!;
        controls.Remove();
        merged.Add(controls);
        dictionary.SetAttributeValue(XNamespace.Xmlns + "ui", ui.NamespaceName);
        dictionary.SetAttributeValue(XNamespace.Xmlns + "x", key.NamespaceName);
        dictionary.SetAttributeValue(
            XNamespace.Xmlns + "behaviors",
            "clr-namespace:optimizerDuck.UI.Behaviors;assembly=optimizerDuck"
        );
        foreach (var style in source.Elements(source.Name.Namespace + "Style"))
        {
            if (styles.Contains((string?)(style.Attribute(key) ?? style.Attribute("TargetType"))))
                dictionary.Add(style);
        }
    }
}
