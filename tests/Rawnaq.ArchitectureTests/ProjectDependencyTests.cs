using System.Xml.Linq;

namespace Rawnaq.ArchitectureTests;

public sealed class ProjectDependencyTests
{
    [Theory]
    [InlineData("Rawnaq.Domain", "")]
    [InlineData("Rawnaq.Application", "Rawnaq.Domain")]
    [InlineData("Rawnaq.Infrastructure", "Rawnaq.Application;Rawnaq.Domain")]
    [InlineData("Rawnaq.Web", "Rawnaq.Application;Rawnaq.Infrastructure")]
    public void ProductionProjectsDeclareOnlyApprovedReferences(string project, string references)
    {
        var file = Path.Combine(FindRepositoryRoot(), "src", project, project + ".csproj");
        var document = XDocument.Load(file);
        var actual = document.Descendants("ProjectReference")
            .Select(reference => Path.GetFileNameWithoutExtension((string?)reference.Attribute("Include")))
            .Order();
        var expected = references.Split(';', StringSplitOptions.RemoveEmptyEntries).Order();

        Assert.Equal(expected, actual);
        if (project is "Rawnaq.Domain" or "Rawnaq.Application")
        {
            Assert.Empty(document.Descendants("PackageReference"));
            Assert.Empty(document.Descendants("FrameworkReference"));
        }
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Rawnaq.slnx")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("The Rawnaq solution could not be found.");
    }
}
