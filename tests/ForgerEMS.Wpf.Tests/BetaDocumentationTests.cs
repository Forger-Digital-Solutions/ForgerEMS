using System;
using System.IO;

namespace ForgerEMS.Wpf.Tests;

public sealed class BetaDocumentationTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "ForgerEMS.sln")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Could not locate ForgerEMS.sln from test base directory.");
        }
    }

    [Fact]
    public void BetaDocs_v1_1_11_Exist()
    {
        var root = RepoRoot;
        Assert.True(File.Exists(Path.Combine(root, "docs", "BETA_HUMAN_TESTING_CHECKLIST_v1.1.11.md")));
        Assert.True(File.Exists(Path.Combine(root, "docs", "MISSING_BEFORE_HUMAN_TESTING_v1.1.11.md")));
        Assert.True(File.Exists(Path.Combine(root, "docs", "BETA_TESTER_QUICKSTART.md")));
        Assert.True(File.Exists(Path.Combine(root, "docs", "BETA_ISSUE_REPORT_TEMPLATE.md")));
    }

    [Fact]
    public void LegalBundleDocs_Exist()
    {
        var root = RepoRoot;
        foreach (var name in new[]
                 {
                     "FAQ.md", "LEGAL.md", "PRIVACY.md", "THIRD_PARTY_NOTICES.md", "ABOUT_FORGEREMS.md"
                     , "TERMS_OF_USE.md", "PRIVACY_AND_DATA_HANDLING.md", "LEGAL_NOTICES.md", "USER_CONSENT_FLOW.md",
                     "RELEASE_NOTES_v1.2.4-preview.4.md", "reports/FORGEREMS_V1_2_3_FULL_PROJECT_AUDIT.md"
                 })
        {
            Assert.True(File.Exists(Path.Combine(root, "docs", name)), $"Missing docs/{name}");
        }
    }

    [Fact]
    public void Faq_HasExpectedSections()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot, "docs", "FAQ.md"));
        Assert.Contains("SmartScreen", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CHECKSUMS", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Not measured", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("USB mapping", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("upload", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Manual Required", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LOCALAPPDATA", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DOWNLOAD_TROUBLESHOOTING.md", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("FIRST_TESTER_DOWNLOAD_FLOW.md", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Legal_DocumentsTechnicianAssistScopeAndNoGuaranteedOutcomes()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot, "docs", "LEGAL.md"));
        Assert.Contains("technician-assist", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not a replacement", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Guaranteed", text, StringComparison.Ordinal);
        Assert.Contains("data recovery", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("malware removal", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("hardware diagnosis", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("compatibility", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("legal", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Faq_DocumentsTechnicianAssistAndSupportBundlePrivacy()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot, "docs", "FAQ.md"));
        Assert.Contains("technician-assist", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("review every bundle", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not automatically upload", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Unknown", text, StringComparison.Ordinal);
        Assert.Contains("NotExposed", text, StringComparison.Ordinal);
    }

    [Fact]
    public void About_DocumentsTechnicianAssistAndCoverageLimits()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot, "docs", "ABOUT_FORGEREMS.md"));
        Assert.Contains("technician-assist", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Unknown", text, StringComparison.Ordinal);
        Assert.Contains("NotExposed", text, StringComparison.Ordinal);
        Assert.Contains("Inferred", text, StringComparison.Ordinal);
        Assert.Contains("coverage limits", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not automatically upload", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Readme_MentionsCurrentReleaseAndFaq()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot, "README.md"));
        // Historical safety warnings also name old versions. Check the actual release link.
        Assert.Matches(@"\*\*Current public preview\*\* \[(v\d+\.\d+\.\d+-preview\.\d+)\]\(https://github\.com/Forger-Digital-Solutions/Forger.playwright-mcp/fds-release/releases/tag/\1\)", text);
        Assert.DoesNotContain("KYRA", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("docs/DOWNLOAD_TROUBLESHOOTING.md", text, StringComparison.Ordinal);
        Assert.Contains("docs/FAQ.md", text, StringComparison.Ordinal);
        Assert.Contains("docs/TERMS_OF_USE.md", text, StringComparison.Ordinal);
        Assert.Contains("portable ZIP", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CurrentLegalDocs_ReferenceVersionAndConsentBoundaries()
    {
        var terms = File.ReadAllText(Path.Combine(RepoRoot, "docs", "TERMS_OF_USE.md"));
        var privacy = File.ReadAllText(Path.Combine(RepoRoot, "docs", "PRIVACY_AND_DATA_HANDLING.md"));
        var consent = File.ReadAllText(Path.Combine(RepoRoot, "docs", "USER_CONSENT_FLOW.md"));
        var releaseNotes = File.ReadAllText(Path.Combine(RepoRoot, "docs", "RELEASE_NOTES_v1.2.4.md"));

        Assert.Contains("2026-10-06.v1.2.4", terms, StringComparison.Ordinal);
        Assert.Contains("v1.2.4", terms, StringComparison.Ordinal);
        Assert.Contains("not a finished enterprise product", terms, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("support bundles", privacy, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("terms-consent.json", consent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("update", releaseNotes, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("v1.2.4", releaseNotes, StringComparison.Ordinal);
    }

    [Fact]
    public void PublicPreview_v1_2_0_Docs_Exist()
    {
        var root = RepoRoot;
        foreach (var name in new[]
                 {
                     "ENVIRONMENT.md",
                     "ARCHITECTURE-INTEGRATION-v1.2.0.md",
                     "UPDATE-SYSTEM-v1.2.0.md",
                     "PUBLIC_PREVIEW_CHECKLIST_v1.2.0.md",
                     "marketing/KICKSTARTER-DRAFT.md",
                     "marketing/SOCIAL-POSTS.md",
                     "marketing/SCREENSHOT-SHOTLIST.md",
                     "marketing/PUBLIC-FAQ.md",
                     "PUBLIC_PREVIEW_MANUAL_QA_v1.2.0-preview.1.md"
                 })
        {
            Assert.True(File.Exists(Path.Combine(root, "docs", name)), $"Missing docs/{name}");
        }
    }

    [Fact]
    public void MechanicalRcDocs_v1_1_12_Exist()
    {
        var root = RepoRoot;
        foreach (var name in new[]
                 {
                     "DOWNLOAD_TROUBLESHOOTING.md",
                     "FIRST_TESTER_DOWNLOAD_FLOW.md",
                     "RELEASE_NOTES_v1.1.12-rc.1.md",
                     "RELEASE_NOTES_v1.1.12-rc.2.md",
                     "SCRIPT_AUDIT_v1.1.12-rc.1.md",
                     "UI_DUPLICATE_AUDIT_v1.1.12-rc.1.md",
                     "MECHANICAL_SMOKE_TEST_MATRIX_v1.1.12-rc.1.md",
                     "TOOLKIT_CONTENT_AUDIT_v1.1.12-rc.1.md",
                     "PERFORMANCE_AUDIT_v1.1.12-rc.1.md",
                     "SECURITY_PRIVACY_AUDIT_v1.1.12-rc.1.md",
                     "CI_RELEASE_AUDIT_v1.1.12-rc.1.md",
                     "BETA_RC_GO_NO_GO_v1.1.12-rc.1.md",
                     "BETA_RC_GO_NO_GO_v1.1.12-rc.2.md",
                     "GIT_CLEANLINESS_AUDIT_v1.1.12-rc.1.md"
                 })
        {
            Assert.True(File.Exists(Path.Combine(root, "docs", name)), $"Missing docs/{name}");
        }
    }

    [Fact]
    public void ReleaseNotes_v1_1_12_Rc2_RecommendsZipFirst()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot, "docs", "RELEASE_NOTES_v1.1.12-rc.2.md"));
        Assert.Contains("ForgerEMS-v1.1.12-rc.2.zip", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ForgerEMS-Beta-v1.1.12-rc.2.zip", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("START_HERE.bat", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Advanced", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UpdateSystem_DoesNotClaimPrereleaseTagsArePublished()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot, "docs", "UPDATE_SYSTEM.md"));
        // The only published release is v1.2.3-preview.1; prerelease-shaped tags must not
        // be described as published history.
        Assert.DoesNotContain("remain published", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("published history", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not imply those tags are published", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unsignedCandidate", text, StringComparison.Ordinal); // unsigned warning preserved
    }

    [Fact]
    public void KyraProvider_Setup_doc_is_removed()
    {
        Assert.False(File.Exists(Path.Combine(RepoRoot, "docs", "KYRA_PROVIDER_ENVIRONMENT_SETUP.md")));
    }
}
