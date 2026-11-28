using Gabinety.Web.Api;
using Gabinety.Web.Text;

namespace Gabinety.Web.Components.Pages.AgentArea;

/// <summary><c>Known</c> is false when the fact could not be read (it is then never offered as the next step).</summary>
public sealed record NextStep(string Title, string Text, bool Done, string Href, string Key, bool Known = true);

/// <summary>
/// "What next": verification, then offers, each with the one place it is done. The first step that is not done is the next step. Pure: the dashboard
/// loads the facts and this class decides. (E-03: the platform is the seller, so there is no payments step for the provider.)
/// </summary>
public static class NextSteps
{
    public static IReadOnlyList<NextStep> Build(AgentPrivateDto profile, IReadOnlyList<PackagePrivateDto> offers)
    {
        var approved = profile.Status == "Approved";
        return
        [
            new(PlAgent.Dashboard.StepVerification, approved ? PlAgent.Dashboard.StepVerificationDone : profile.Status == "Submitted" ? PlAgent.Dashboard.StepVerificationWaiting : PlAgent.Dashboard.StepVerificationTodo,
                approved, AgentPaths.Home, "verification"),
            new(PlAgent.Dashboard.StepOffers, offers.Any(o => o.IsActive) ? PlAgent.Dashboard.StepOffersDone : PlAgent.Dashboard.StepOffersTodo, offers.Any(o => o.IsActive), AgentPaths.Offers, "offers"),
        ];
    }

    /// <summary>The first step that is not done (and could be read), or null when everything is.</summary>
    public static NextStep? Next(IReadOnlyList<NextStep> steps) => steps.FirstOrDefault(s => !s.Done && s.Known);
}
