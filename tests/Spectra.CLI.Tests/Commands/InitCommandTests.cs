using Microsoft.Extensions.Logging;
using Spectra.CLI.Commands.Init;
using Spectra.CLI.Infrastructure;

namespace Spectra.CLI.Tests.Commands;

public class InitCommandTests : IDisposable
{
    private readonly string _testDir;
    private readonly ILogger<InitHandler> _logger;

    public InitCommandTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), "spectra-tests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(_testDir);

        var loggerFactory = LoggingSetup.CreateLoggerFactory(VerbosityLevel.Quiet);
        _logger = loggerFactory.CreateLogger<InitHandler>();
    }

    /// <summary>
    /// Spec 096: how many lines are exactly <paramref name="pattern"/>. A substring count no longer works — the
    /// <c># spectra-offered:</c> marker line names every pattern too.
    /// </summary>
    private static int PatternLines(string content, string pattern) =>
        content.Replace("\r\n", "\n").Split('\n').Count(l => l.Trim() == pattern);

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            Directory.Delete(_testDir, recursive: true);
        }
    }

    /// <summary>
    /// Spec 106 (FR-004, FR-022): init never writes <c>source.local_dirs</c>, and a re-init without <c>--force</c> leaves a
    /// multi-folder config untouched.
    /// </summary>
    [Fact]
    public async Task HandleAsync_NeverWritesLocalDirs_AndReInitKeepsAMultiFolderConfig()
    {
        var handler = new InitHandler(_logger, _testDir);
        Assert.Equal(ExitCodes.Success, await handler.HandleAsync(force: false, skipSkills: true));
        var configPath = Path.Combine(_testDir, "spectra.config.json");
        Assert.DoesNotContain("local_dirs", await File.ReadAllTextAsync(configPath), StringComparison.Ordinal);

        const string multi = "{\"source\": {\"local_dirs\": [\"docs/\", \"product/specs/\"]}}";
        await File.WriteAllTextAsync(configPath, multi);
        Assert.Equal(ExitCodes.Error, await new InitHandler(_logger, _testDir).HandleAsync(force: false, skipSkills: true));
        Assert.Equal(multi, await File.ReadAllTextAsync(configPath));
    }

    [Fact]
    public async Task HandleAsync_InEmptyDirectory_CreatesConfigAndFolders()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        // Verify config file
        var configPath = Path.Combine(_testDir, "spectra.config.json");
        Assert.True(File.Exists(configPath), "Config file should exist");

        // Verify directories
        Assert.True(Directory.Exists(Path.Combine(_testDir, "docs")), "docs/ should exist");
        Assert.True(Directory.Exists(Path.Combine(_testDir, "test-cases")), "test-cases/ should exist");

        // RETIRED CONTRACT: init used to emit a pre-inversion generation skill at
        // .github/skills/test-generation/SKILL.md (it named MCP write tools that no longer exist
        // after the Spec 059 generation inversion). That emit was removed as dead code; generation
        // now lives in .claude/skills/. Assert the new behaviour: no .github/skills/ is created.
        Assert.False(Directory.Exists(Path.Combine(_testDir, ".github", "skills")),
            ".github/skills/ should NOT be created (retired pre-inversion generation skill)");
    }

    [Fact]
    public async Task HandleAsync_WithExistingConfig_FailsWithoutForce()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Create existing config
        var configPath = Path.Combine(_testDir, "spectra.config.json");
        await File.WriteAllTextAsync(configPath, "{}");

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Error, exitCode);
    }

    [Fact]
    public async Task HandleAsync_WithExistingConfig_SucceedsWithForce()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Create existing config
        var configPath = Path.Combine(_testDir, "spectra.config.json");
        await File.WriteAllTextAsync(configPath, "{}");

        // Act
        var exitCode = await handler.HandleAsync(force: true);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        // Verify config was overwritten with default content
        var content = await File.ReadAllTextAsync(configPath);
        Assert.Contains("source", content);
        Assert.Contains("tests", content);
        Assert.Contains("ai", content);
    }

    [Fact]
    public async Task HandleAsync_WithExistingGitIgnore_AddsLockPattern()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Create existing .gitignore
        var gitIgnorePath = Path.Combine(_testDir, ".gitignore");
        await File.WriteAllTextAsync(gitIgnorePath, "node_modules/\n*.log\n");

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        var content = await File.ReadAllTextAsync(gitIgnorePath);
        Assert.Contains(".spectra.lock", content);
    }

    [Fact]
    public async Task HandleAsync_WithGitIgnoreContainingLockPattern_DoesNotDuplicate()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Create existing .gitignore with lock pattern
        var gitIgnorePath = Path.Combine(_testDir, ".gitignore");
        await File.WriteAllTextAsync(gitIgnorePath, ".spectra.lock\n");

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        var content = await File.ReadAllTextAsync(gitIgnorePath);
        Assert.Equal(1, PatternLines(content, ".spectra.lock"));
    }

    [Fact]
    public async Task HandleAsync_GitIgnoresRunStatusFiles_WithoutDuplicates()
    {
        // Spec 078: classify-only runs still write these; they must not dirty `git status`.
        var gitIgnorePath = Path.Combine(_testDir, ".gitignore");
        await File.WriteAllTextAsync(gitIgnorePath, "node_modules/\n");

        Assert.Equal(ExitCodes.Success, await new InitHandler(_logger, _testDir).HandleAsync(force: false));
        Assert.Equal(ExitCodes.Success, await new InitHandler(_logger, _testDir).HandleAsync(force: true));

        var content = await File.ReadAllTextAsync(gitIgnorePath);
        Assert.Equal(1, PatternLines(content, ".spectra-result.json"));
        Assert.Equal(1, PatternLines(content, ".spectra-progress.html"));
        Assert.Equal(1, PatternLines(content, ".spectra/criteria.lock")); // Spec 079
    }

    [Fact]
    public async Task HandleAsync_ConfigContainsValidJson()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        var configPath = Path.Combine(_testDir, "spectra.config.json");
        var content = await File.ReadAllTextAsync(configPath);

        // Should be valid JSON (no exception thrown)
        var config = System.Text.Json.JsonDocument.Parse(content);

        // Verify structure
        Assert.True(config.RootElement.TryGetProperty("source", out _));
        Assert.True(config.RootElement.TryGetProperty("tests", out _));
        Assert.True(config.RootElement.TryGetProperty("ai", out _));
    }

    [Fact]
    public async Task HandleAsync_InstallsExecutionAgentFile()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        // skill-pair-merge: merged spectra-execute skill (not old spectra-execution agent) installs here.
        var agentPath = Path.Combine(_testDir, ".claude", "skills", "spectra-execute", "SKILL.md");
        Assert.True(File.Exists(agentPath), "Execute skill file should exist under .claude/skills/spectra-execute/");

        var content = await File.ReadAllTextAsync(agentPath);
        Assert.Contains("spectra-execute", content);
        Assert.Contains("SPECTRA Execute SKILL", content);
        // No GPT-4o pin, no Copilot Spaces.
        Assert.DoesNotContain("GPT-4o", content);
        Assert.DoesNotContain("copilot_space", content);
        // No .github/ install remains.
        Assert.False(File.Exists(Path.Combine(_testDir, ".github", "agents", "spectra-execution.agent.md")));
    }

    [Fact]
    public async Task HandleAsync_InstallsExecutionSkillFile()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        // skill-pair-merge: merged spectra-execute skill installs under .claude/skills/spectra-execute/.
        var skillPath = Path.Combine(_testDir, ".claude", "skills", "spectra-execute", "SKILL.md");
        Assert.True(File.Exists(skillPath), "Execute skill file should exist under .claude/skills/spectra-execute/");

        var content = await File.ReadAllTextAsync(skillPath);
        Assert.Contains("spectra-execute", content);
        Assert.False(File.Exists(Path.Combine(_testDir, ".github", "skills", "spectra-execute", "SKILL.md")));
        Assert.False(File.Exists(Path.Combine(_testDir, ".claude", "skills", "spectra-execution", "SKILL.md")));
    }

    [Fact]
    public async Task HandleAsync_WithExistingAgentFile_SkipsWithoutForce()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Create existing execute skill file (skill-pair-merge: .claude/skills/spectra-execute/ install target)
        var agentDir = Path.Combine(_testDir, ".claude", "skills", "spectra-execute");
        Directory.CreateDirectory(agentDir);
        var agentPath = Path.Combine(agentDir, "SKILL.md");
        await File.WriteAllTextAsync(agentPath, "# Custom Agent Content");

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        // Verify original content preserved
        var content = await File.ReadAllTextAsync(agentPath);
        Assert.Equal("# Custom Agent Content", content);
    }

    [Fact]
    public async Task HandleAsync_WithExistingAgentFile_OverwritesWithForce()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Create existing execute skill file (skill-pair-merge: .claude/skills/spectra-execute/ install target)
        var agentDir = Path.Combine(_testDir, ".claude", "skills", "spectra-execute");
        Directory.CreateDirectory(agentDir);
        var agentPath = Path.Combine(agentDir, "SKILL.md");
        await File.WriteAllTextAsync(agentPath, "# Custom Agent Content");

        // Act
        var exitCode = await handler.HandleAsync(force: true);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        // Verify content was overwritten with the merged execute skill content.
        var content = await File.ReadAllTextAsync(agentPath);
        Assert.Contains("SPECTRA Execute SKILL", content);
    }

    [Fact]
    public async Task HandleAsync_AgentFilesHaveVersionComment()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        // skill-pair-merge: merged skill installs as spectra-execute.
        var agentPath = Path.Combine(_testDir, ".claude", "skills", "spectra-execute", "SKILL.md");
        var content = await File.ReadAllTextAsync(agentPath);
        Assert.Contains("name: spectra-execute", content);
    }

    [Fact]
    public async Task HandleAsync_CreatesDeployWorkflow()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);

        var workflowPath = Path.Combine(_testDir, ".github", "workflows", "deploy-dashboard.yml");
        Assert.True(File.Exists(workflowPath), "Deploy workflow should exist");

        var content = await File.ReadAllTextAsync(workflowPath);
        Assert.Contains("Deploy SPECTRA Dashboard", content);
        Assert.Contains("cloudflare/wrangler-action", content);
        // Verify no actual secrets embedded
        Assert.DoesNotContain("sk-", content);
        Assert.DoesNotContain("ghp_", content);
    }

    [Fact]
    public async Task HandleAsync_ExistingDeployWorkflow_DoesNotOverwrite()
    {
        // Arrange
        var handler = new InitHandler(_logger, _testDir);
        var workflowDir = Path.Combine(_testDir, ".github", "workflows");
        Directory.CreateDirectory(workflowDir);
        var workflowPath = Path.Combine(workflowDir, "deploy-dashboard.yml");
        await File.WriteAllTextAsync(workflowPath, "# Custom workflow");

        // Act
        var exitCode = await handler.HandleAsync(force: false);

        // Assert
        Assert.Equal(ExitCodes.Success, exitCode);
        var content = await File.ReadAllTextAsync(workflowPath);
        Assert.Equal("# Custom workflow", content);
    }

    [Fact]
    public async Task HandleAsync_CreatesDefaultProfileYaml()
    {
        var handler = new InitHandler(_logger, _testDir);

        var exitCode = await handler.HandleAsync(force: false);

        Assert.Equal(ExitCodes.Success, exitCode);
        var profilePath = Path.Combine(_testDir, "profiles", "_default.yaml");
        Assert.True(File.Exists(profilePath), "profiles/_default.yaml should exist");
        var content = await File.ReadAllTextAsync(profilePath);
        Assert.Contains("format:", content);
        Assert.Contains("fields:", content);
    }

    [Fact]
    public async Task HandleAsync_CreatesCustomizationGuide()
    {
        var handler = new InitHandler(_logger, _testDir);

        var exitCode = await handler.HandleAsync(force: false);

        Assert.Equal(ExitCodes.Success, exitCode);
        var guidePath = Path.Combine(_testDir, "CUSTOMIZATION.md");
        Assert.True(File.Exists(guidePath), "CUSTOMIZATION.md should exist at project root");
        var content = await File.ReadAllTextAsync(guidePath);
        Assert.Contains("# SPECTRA Customization Guide", content);
        Assert.Contains("profiles/_default.yaml", content);
    }

    [Fact]
    public async Task HandleAsync_RegistersNewFilesInSkillsManifest()
    {
        var handler = new InitHandler(_logger, _testDir);

        var exitCode = await handler.HandleAsync(force: false);

        Assert.Equal(ExitCodes.Success, exitCode);
        var manifestPath = Path.Combine(_testDir, ".spectra", "skills-manifest.json");
        Assert.True(File.Exists(manifestPath), "skills-manifest.json should exist");
        var manifestContent = await File.ReadAllTextAsync(manifestPath);
        Assert.Contains("_default.yaml", manifestContent);
        Assert.Contains("CUSTOMIZATION.md", manifestContent);
    }

    [Fact]
    public async Task HandleAsync_CreatesQuickstartSkill()
    {
        var handler = new InitHandler(_logger, _testDir);

        var exitCode = await handler.HandleAsync(force: false);

        Assert.Equal(ExitCodes.Success, exitCode);
        var quickstartPath = Path.Combine(_testDir, ".claude", "skills", "spectra-quickstart", "SKILL.md");
        Assert.True(File.Exists(quickstartPath), "spectra-quickstart SKILL.md should exist");
        var content = await File.ReadAllTextAsync(quickstartPath);
        Assert.Contains("name: spectra-quickstart", content);
        Assert.Contains("# SPECTRA Quickstart Guide", content);

        // Manifest should track it
        var manifestPath = Path.Combine(_testDir, ".spectra", "skills-manifest.json");
        var manifestContent = await File.ReadAllTextAsync(manifestPath);
        Assert.Contains("spectra-quickstart", manifestContent);
    }

    [Fact]
    public async Task HandleAsync_SkipSkills_DoesNotCreateQuickstartSkill()
    {
        var handler = new InitHandler(_logger, _testDir);

        var exitCode = await handler.HandleAsync(force: false, skipSkills: true);

        Assert.Equal(ExitCodes.Success, exitCode);
        var quickstartPath = Path.Combine(_testDir, ".claude", "skills", "spectra-quickstart", "SKILL.md");
        Assert.False(File.Exists(quickstartPath), "spectra-quickstart SKILL.md should NOT exist when --skip-skills");
    }

    [Fact]
    public async Task HandleAsync_CreatesUsageGuide()
    {
        var handler = new InitHandler(_logger, _testDir);

        var exitCode = await handler.HandleAsync(force: false);

        Assert.Equal(ExitCodes.Success, exitCode);
        var usagePath = Path.Combine(_testDir, "USAGE.md");
        Assert.True(File.Exists(usagePath), "USAGE.md should exist at project root");
        var content = await File.ReadAllTextAsync(usagePath);
        Assert.Contains("# SPECTRA Usage Guide", content);
        Assert.Contains("Generating Test Cases", content);

        // Manifest should track it
        var manifestPath = Path.Combine(_testDir, ".spectra", "skills-manifest.json");
        var manifestContent = await File.ReadAllTextAsync(manifestPath);
        Assert.Contains("USAGE.md", manifestContent);
    }

    [Fact]
    public async Task HandleAsync_SkipSkills_DoesNotCreateUsageGuide()
    {
        var handler = new InitHandler(_logger, _testDir);

        var exitCode = await handler.HandleAsync(force: false, skipSkills: true);

        Assert.Equal(ExitCodes.Success, exitCode);
        var usagePath = Path.Combine(_testDir, "USAGE.md");
        Assert.False(File.Exists(usagePath), "USAGE.md should NOT exist when --skip-skills");
    }

    // Spec 083 F1: the config `spectra init` writes shows where criteria go.
    [Fact]
    public async Task Init_WritesCoverageSection()
    {
        var exitCode = await new InitHandler(_logger, _testDir).HandleAsync(force: false);

        Assert.Equal(ExitCodes.Success, exitCode);
        using var config = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(_testDir, "spectra.config.json")));
        var coverage = config.RootElement.GetProperty("coverage");
        Assert.Equal("docs/criteria", coverage.GetProperty("criteria_dir").GetString());
        Assert.Equal("docs/criteria/_criteria_index.yaml", coverage.GetProperty("criteria_file").GetString());
    }

    // Spec 084 FR-010: the baseline lock and the triage scratch are ignored; the baselines and snapshots are not.
    [Fact]
    public async Task Init_GitIgnoresBaselineScratch_ButNotTheBaselineOrSnapshots()
    {
        var gitIgnorePath = Path.Combine(_testDir, ".gitignore");

        Assert.Equal(ExitCodes.Success, await new InitHandler(_logger, _testDir).HandleAsync(force: false));
        Assert.Equal(ExitCodes.Success, await new InitHandler(_logger, _testDir).HandleAsync(force: true));

        var content = await File.ReadAllTextAsync(gitIgnorePath);
        Assert.Equal(1, PatternLines(content, ".spectra/baseline.lock"));
        Assert.Equal(1, PatternLines(content, ".spectra/update-triage.json"));
        Assert.DoesNotContain("source-snapshots", content);
        Assert.DoesNotContain("_source-baseline", content);
    }
}
