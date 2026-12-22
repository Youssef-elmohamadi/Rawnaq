using Rawnaq.Application.Projects;
using Rawnaq.Domain.Projects;

namespace Rawnaq.Web.Pages.Account.Projects;

public static class ProjectJourney
{
    public static ProjectStep? ResumeStep(ProjectRow project, ProjectAccess access)
    {
        if (!access.Edit || project.Status is not (ProjectStatus.Draft or ProjectStatus.Importing or ProjectStatus.MappingRequired))
            return null;

        return project.Step switch
        {
            ProjectStep.Information when project.Status != ProjectStatus.Draft => ProjectStep.Preferences,
            ProjectStep.Review when project.Products == 0 && project.Images == 0 => ProjectStep.Upload,
            ProjectStep.Information or ProjectStep.Preferences or ProjectStep.Upload or ProjectStep.Mapping or ProjectStep.Review => project.Step,
            _ => null
        };
    }

    public static (string Page, string? Section, string Label) Destination(ProjectStep step) => step switch
    {
        ProjectStep.Preferences => ("./Details", "preferences", "Project.Preferences"),
        ProjectStep.Upload => ("./Details", "upload", "Project.Upload"),
        ProjectStep.Mapping => ("./Details", "mapping", "Project.Mapping"),
        ProjectStep.Review => ("./Review", null, "Project.Review"),
        _ => ("./Details", null, "Project.Information")
    };
}

public sealed record ProjectResumeAction(ProjectRow Row, ProjectStep Step, long Workspace, string Culture);
