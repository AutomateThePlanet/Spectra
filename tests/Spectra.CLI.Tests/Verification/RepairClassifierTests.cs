using Spectra.CLI.Verification;
using Spectra.Core.Models.Grounding;

namespace Spectra.CLI.Tests.Verification;

/// <summary>
/// generation.repair: which unsupported claims a repair can fix. A repair rewrites what the test <i>invented</i>; a claim the
/// document simply doesn't state (test data, preconditions, environment, exact UI text) has no source to be repaired from.
/// </summary>
public sealed class RepairClassifierTests
{
    private static CriticFinding F(string element, string claim, string? reason, FindingStatus status = FindingStatus.Unverified) =>
        new() { Element = element, Claim = claim, Status = status, Reason = reason };

    [Theory]
    [InlineData("Precondition", "A user with 31 GB stored", "The documentation does not describe the account setup")]
    [InlineData("Test Data", "username qa_user", "No such account is mentioned")]
    [InlineData("Expected Result", "Message 'Quota exceeded, upgrade your plan' is shown", "The exact message text is not stated in the documentation")]
    [InlineData("Step 2", "Enter the password Secret123!", "A specific password is not given in the documentation")]
    [InlineData("Precondition", "The environment runs staging", "Environment setup is not documented")]
    public void ClaimsOnlyTheDocumentCouldSupply_AreDocumentDetail(string element, string claim, string reason)
    {
        Assert.True(RepairClassifier.IsDocDetail(F(element, claim, reason)));
    }

    [Theory]
    [InlineData("Expected Result", "An email is sent to the owner", "The documentation does not mention any email")]
    [InlineData("Step 3", "The share link is revoked after 7 days", "The documentation says links expire after 30 days")]
    [InlineData("Expected Result", "1 km = 100 nm", "Arithmetic error: 1 km is 10^12 nm")]
    [InlineData("Expected Result", "Upload of 31 GB is refused", "Boundary value does not match the documented 30 GB maximum")]
    [InlineData("Precondition", "Admin rights are required", "Contradicts the documentation: any user may upload")]
    public void ClaimsAboutBehaviour_AreInvented_AndRepaired(string element, string claim, string reason)
    {
        Assert.False(RepairClassifier.IsDocDetail(F(element, claim, reason)));
    }

    [Fact]
    public void AHallucinatedFinding_IsNeverDocumentDetail_EvenForTestData()
    {
        Assert.False(RepairClassifier.IsDocDetail(F("Test Data", "quota is 5 GB", "invented", FindingStatus.Hallucinated)));
    }

    [Fact]
    public void Auto_AllDocumentDetail_IsNeedsDocDetail_AndWritesThePartialReason()
    {
        var decision = RepairClassifier.Decide(
        [
            F("Precondition", "A user with 31 GB stored", "account setup is not documented"),
            F("Expected Result", "Message 'Quota exceeded' is shown", "The exact message text is not stated"),
            new CriticFinding { Element = "Step 1", Claim = "Open settings", Status = FindingStatus.Grounded, Evidence = "Open settings" }
        ], "auto");

        Assert.Equal(RepairClassifier.NeedsDocDetail, decision.Disposition);
        Assert.Equal("needs-doc-detail", decision.PartialReason);
        Assert.False(decision.WantsRepair);
        Assert.Empty(decision.Invented);
        Assert.Equal(2, decision.DocDetail.Count);
    }

    [Fact]
    public void Auto_OneInventedClaim_IsRepaired_AndOnlyThatClaimIsListedAsInvented()
    {
        var decision = RepairClassifier.Decide(
        [
            F("Precondition", "A user with 31 GB stored", "account setup is not documented"),
            F("Expected Result", "An email is sent", "The documentation does not mention any email")
        ], "auto");

        Assert.Equal(RepairClassifier.Repair, decision.Disposition);
        Assert.True(decision.WantsRepair);
        Assert.Null(decision.PartialReason);
        Assert.Equal("An email is sent", Assert.Single(decision.Invented).Claim);
        Assert.Single(decision.DocDetail);
    }

    [Fact]
    public void APartialWithoutListedClaims_IsRepaired_AsBefore()
    {
        Assert.Equal(RepairClassifier.Repair, RepairClassifier.Decide([], "auto").Disposition);
    }

    [Fact]
    public void Off_NeverRepairs_AndSaysSo()
    {
        var decision = RepairClassifier.Decide([F("Expected Result", "An email is sent", "not mentioned")], "off");

        Assert.Equal(RepairClassifier.RepairOff, decision.Disposition);
        Assert.Equal("repair-off", decision.PartialReason);
        Assert.False(decision.WantsRepair);
    }

    [Fact]
    public void Ask_AsksOnlyWhenARepairCouldHelp()
    {
        var invented = RepairClassifier.Decide([F("Expected Result", "An email is sent", "not mentioned")], "ask");
        var detail = RepairClassifier.Decide([F("Precondition", "31 GB stored", "setup is not documented")], "ask");

        Assert.Equal(RepairClassifier.Ask, invented.Disposition);
        Assert.True(invented.WantsRepair);
        Assert.Equal(RepairClassifier.NeedsDocDetail, detail.Disposition);
    }

    [Fact]
    public void DecideForVerdictJson_OnlyDecidesPartialVerdicts()
    {
        const string grounded = """{"verdict":"grounded","score":0.95,"findings":[]}""";
        const string partial = """{"verdict":"partial","score":0.6,"findings":[{"element":"Precondition","claim":"31 GB stored","status":"unverified","reason":"account setup is not documented"}]}""";

        Assert.Null(RepairClassifier.DecideForVerdictJson(grounded, "auto"));
        Assert.Equal(RepairClassifier.NeedsDocDetail, RepairClassifier.DecideForVerdictJson(partial, "auto")!.Disposition);
        Assert.Null(RepairClassifier.DecideForVerdictJson("not json", "auto"));
    }
}
