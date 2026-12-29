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
    public static void AddResources(XElement view)
    {
        var app = Load("App.xaml");
        var resources = app.Elements(app.Name.Namespace + "Application.Resources").Single();
        resources.Name = view.Name.Namespace + (view.Name.LocalName + ".Resources");
        foreach (var source in resources.Descendants().Attributes("Source"))
            source.Value = source.Value.Replace(
                "pack://application:,,,/UI/",
                "pack://application:,,,/optimizerDuck;component/UI/"
            );
        view.AddFirst(resources);
    }
}
