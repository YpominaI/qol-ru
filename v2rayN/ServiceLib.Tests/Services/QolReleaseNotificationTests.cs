namespace ServiceLib.Tests.Services;

public class QolReleaseNotificationTests
{
    [Test]
    public async Task ShouldIgnoreCurrentOtherBranchesDraftsAndRollbackBetas()
    {
        var installed = new Version(7, 25, 6);
        var previousAndUnrelated = new[]
        {
            Release("v7.25.6-qol.1"),
            Release("v7.25.6-qol-beta.6", prerelease: true),
            Release("v7.25.6-qol.1-beta.19", prerelease: true),
            Release("v8.0.3-qol.1-beta.1", prerelease: true),
            Release("v7.25.6-qol.5", draft: true),
        };
        await QolReleaseNotification.FindNewest(previousAndUnrelated, installed, 1).Should().BeNull();
        var releases = previousAndUnrelated.Append(Release("v7.25.6-qol.2-beta.2", prerelease: true));
        await QolReleaseNotification.FindNewest(releases, installed, 1).Should().BeEqualTo("v7.25.6-qol.2-beta.2");
        await QolReleaseNotification.FindNewest(releases.Append(Release("v7.25.6-qol.2")), installed, 1)
            .Should().BeEqualTo("v7.25.6-qol.2");
    }

    private static GitHubRelease Release(string tag, bool prerelease = false, bool draft = false) => new()
    {
        TagName = tag,
        Prerelease = prerelease,
        Draft = draft,
        Assets = [new GitHubReleaseAsset { Name = "v2rayN-QoL-RU-windows-x64.zip" }],
    };
}
