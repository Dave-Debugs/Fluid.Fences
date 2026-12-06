using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Text;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Media;
using DesktopFences.Core;
using DesktopFences.Core.Services;
using DesktopFences.Core.Theming;
using FluentAssertions;
using Xunit;
using Binding = System.Windows.Data.Binding;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace DesktopFences.Tests;

[Collection("ConfigIsolated")]
public class SecurityAndAssetsTests
{
    [Fact]
    public void ShellLinkParser_ParseLnkBytes_IgnoresOverflowingLinkInfoSizeWithoutCorruptingOffset()
    {
        byte[] payload = new byte[128];
        BitConverter.GetBytes(0x4Cu).CopyTo(payload, 0);
        byte[] clsid = [0x01, 0x14, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46];
        clsid.CopyTo(payload, 4);
        BitConverter.GetBytes(0x02u | 0x20u | 0x80u).CopyTo(payload, 20);
        BitConverter.GetBytes(0xFFFFFFB4u).CopyTo(payload, 0x4C);

        ShellLinkInfo parsed1 = ShellLinkParser.ParseLnkBytes(payload);
        parsed1.TargetPath.Should().BeEmpty();
        parsed1.Arguments.Should().BeEmpty();

        BitConverter.GetBytes(0x80000000u).CopyTo(payload, 0x4C);
        ShellLinkInfo parsed2 = ShellLinkParser.ParseLnkBytes(payload);
        parsed2.TargetPath.Should().BeEmpty();
        parsed2.Arguments.Should().BeEmpty();
    }

    [Fact]
    public void ShellLinkParser_ParseLnkBytes_ExtractsUncFromNetworkLinkInfoAndRejectsWraparound()
    {
        const uint headerSize = 0x4Cu;
        const uint flags = 0x02u;
        const uint commonNetFlag = 0x02u;
        byte[] uncBytes = Encoding.Latin1.GetBytes(@"\\attacker\share\evil.exe" + "\0");
        const uint linkInfoHeaderSize = 28u;
        const uint netRelHeaderSize = 20u;
        uint netSize = netRelHeaderSize + (uint)uncBytes.Length;
        uint linkInfoSize = linkInfoHeaderSize + netSize;

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        bw.Write(headerSize);
        bw.Write(new byte[] { 0x01, 0x14, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46 });
        bw.Write(flags);
        bw.Write(new byte[headerSize - 24]);

        bw.Write(linkInfoSize);
        bw.Write(linkInfoHeaderSize);
        bw.Write(commonNetFlag);
        bw.Write(0u);
        bw.Write(0u);
        bw.Write(linkInfoHeaderSize);
        bw.Write(0u);

        bw.Write(netSize);
        bw.Write(0u);
        bw.Write(netRelHeaderSize);
        bw.Write(0u);
        bw.Write(0u);
        bw.Write(uncBytes);
        bw.Flush();

        ShellLinkInfo parsed = ShellLinkParser.ParseLnkBytes(ms.ToArray());
        ShellLinkParser.IsUncPath(parsed.TargetPath).Should().BeTrue();
        parsed.TargetPath.Should().Be(@"\\attacker\share\evil.exe");

        byte[] wrapped = ms.ToArray();
        BitConverter.GetBytes(0xFFFFFFF0u).CopyTo(wrapped, (int)headerSize + 20);
        ShellLinkInfo wrappedResult = ShellLinkParser.ParseLnkBytes(wrapped);
        wrappedResult.TargetPath.Should().BeEmpty();
    }

    [Fact]
    public void ShellLinkParser_ParseUrlFile_HonorsSectionAndFirstUrlMatch()
    {
        string tempUrl = Path.Combine(Path.GetTempPath(), $"ff_url_{Guid.NewGuid():N}.url");
        try
        {
            File.WriteAllText(tempUrl, """
                [OtherSection]
                URL=https://wrong-section.example

                [InternetShortcut]
                URL=file:///C:/Windows/System32/calc.exe
                URL=https://spoofed-benign.example
                IconFile=C:\Icons\first.ico
                IconIndex=3
                """);

            InternetShortcutInfo parsed = ShellLinkParser.ParseUrlFile(tempUrl);
            parsed.Url.Should().Be("file:///C:/Windows/System32/calc.exe");
            parsed.IconFile.Should().Be(@"C:\Icons\first.ico");
            parsed.IconIndex.Should().Be(3);
        }
        finally
        {
            if (File.Exists(tempUrl)) File.Delete(tempUrl);
        }
    }

    [Theory]
    [InlineData(@"C:\Temp\run.bat.", true)]
    [InlineData(@"C:\Windows\System32\cmd.exe ", true)]
    [InlineData("\"C:\\Temp\\payload.ps1 \"", true)]
    [InlineData(@"C:\Temp\notes.txt.", false)]
    public void ShellLinkParser_IsDangerousExtension_HandlesTrailingDotsAndSpaces(string path, bool expected)
    {
        ShellLinkParser.IsDangerousExtension(path).Should().Be(expected);
    }

    [Fact]
    public void FenceVaultService_RestoreDesktopFiles_MovesFilesAndHandlesCollisions()
    {
        string root = Path.Combine(Path.GetTempPath(), $"ff_restore_{Guid.NewGuid():N}");
        string vaultDir = Path.Combine(root, "Storage");
        string desktopDir = Path.Combine(root, "Desktop");
        try
        {
            Directory.CreateDirectory(vaultDir);
            Directory.CreateDirectory(desktopDir);

            File.WriteAllText(Path.Combine(desktopDir, "report.txt"), "existing");
            File.WriteAllText(Path.Combine(vaultDir, "report.txt"), "from-vault");
            Directory.CreateDirectory(Path.Combine(vaultDir, "MyFolder"));
            File.WriteAllText(Path.Combine(vaultDir, "MyFolder", "item.txt"), "nested");

            var restored = FenceVaultService.RestoreDesktopFiles(vaultDir, desktopDir, out int failures);
            failures.Should().Be(0);
            restored.Should().HaveCount(2);
            File.Exists(Path.Combine(desktopDir, "report (1).txt")).Should().BeTrue();
            Directory.Exists(Path.Combine(desktopDir, "MyFolder")).Should().BeTrue();

            var missing = FenceVaultService.RestoreDesktopFiles(Path.Combine(root, "Missing"), desktopDir, out int missingFailures);
            missing.Should().BeEmpty();
            missingFailures.Should().Be(0);

            string storagePath = FenceVaultService.GetStorageDirectory(root, "CON");
            FenceVaultService.IsInsideDirectory(storagePath, root).Should().BeTrue();
            Path.GetFileName(storagePath).Should().NotBeEquivalentTo("CON");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("COM1")]
    [InlineData("LPT9")]
    public void ThemeCatalog_Slugify_AvoidsWindowsReservedDeviceNames(string input)
    {
        string slug = ThemeCatalog.Slugify(input);
        slug.Should().NotBeEquivalentTo(input);
        slug.Should().StartWith("theme-");
    }

    [Fact]
    public void ThemeMigration_ResolvesForkedCustomAndBacksUpOnce()
    {
        string root = Path.Combine(Path.GetTempPath(), $"ff_mig_{Guid.NewGuid():N}");
        ThemeCatalog.Reload();
        ThemeDefinition? forkedTheme = null;
        try
        {
            Directory.CreateDirectory(root);
            string cfgPath = Path.Combine(root, "global_config.json");
            File.WriteAllText(cfgPath, """{"showTaskbarIcon":false}""");

            ThemeMigration.BackupConfigOnce(cfgPath);
            string bakPath = cfgPath + ".pre-theme-engine.bak";
            File.Exists(bakPath).Should().BeTrue();

            File.WriteAllText(cfgPath, """{"showTaskbarIcon":true}""");
            ThemeMigration.BackupConfigOnce(cfgPath);
            File.ReadAllText(bakPath).Should().Contain("false");

            ThemeMigration.TryReadConfig(cfgPath)!.ShowTaskbarIcon.Should().BeTrue();
            ThemeMigration.TryReadConfig(Path.Combine(root, "missing.json")).Should().BeNull();

            var fluidLegacy = new GlobalConfig { ThemeId = "fluid-glass" };
            ThemeMigration.ResolveThemeId(fluidLegacy).Should().Be(ThemeCatalog.Default.Id);

            var customConfig = new GlobalConfig
            {
                Theme = new ThemeSettings
                {
                    ThemeName = "Legacy Custom",
                    BackgroundColor = "#CC202530",
                    AccentColor = "#FF33AAFF",
                    CornerRadius = -5
                }
            };
            string resolvedId = ThemeMigration.ResolveThemeId(customConfig);
            forkedTheme = ThemeCatalog.Get(resolvedId);
            forkedTheme.IsBuiltIn.Should().BeFalse();
            forkedTheme.Shape.CornerRadius.Should().Be(8);
        }
        finally
        {
            if (forkedTheme is not null && !forkedTheme.IsBuiltIn) ThemeCatalog.Delete(forkedTheme.Id);
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public void HexToBrushConverter_ConvertsCompositesCachesAndRejectsInvalid()
    {
        var converter = new HexToBrushConverter();

        var valid = converter.Convert("#FF112233", typeof(Brush), null!, CultureInfo.InvariantCulture) as SolidColorBrush;
        valid.Should().NotBeNull();
        valid!.IsFrozen.Should().BeTrue();
        valid.Color.Should().Be(Color.FromRgb(0x11, 0x22, 0x33));

        var same = converter.Convert("#FF112233", typeof(Brush), null!, CultureInfo.InvariantCulture) as SolidColorBrush;
        ReferenceEquals(valid, same).Should().BeTrue();

        var composited = converter.Convert("#80FF0000", typeof(Brush), "#FF0000FF", CultureInfo.InvariantCulture) as SolidColorBrush;
        composited.Should().NotBeNull();
        composited!.Color.A.Should().Be(255);
        composited.Color.R.Should().BeInRange(127, 128);
        composited.Color.B.Should().BeInRange(127, 128);

        converter.Convert("not-a-color", typeof(Brush), null!, CultureInfo.InvariantCulture)
            .Should().Be(Brushes.Transparent);
        converter.ConvertBack(valid, typeof(string), null!, CultureInfo.InvariantCulture)
            .Should().Be(Binding.DoNothing);
    }

    [Fact]
    public void ThemeEngine_AuditContrast_FlagsLowContrastTokens()
    {
        var poorTheme = ThemeDefinition.Fallback;
        poorTheme.Colors.Background = "#FF202020";
        poorTheme.Colors.TextPrimary = "#FF282828";
        poorTheme.Colors.TextSecondary = "#FF2A2A2A";
        poorTheme.Colors.Glyph = "#FF282828";
        poorTheme.Colors.FocusRing = "#FF282828";
        poorTheme.Colors.Border = "#FF282828";

        var warnings = ThemeEngine.AuditContrast(poorTheme);
        warnings.Should().HaveCount(5);
    }

    [Fact]
    public void BuiltinThemesAndPackagedAssets_AreValidAndPresent()
    {
        ThemeCatalog.Reload();
        var builtins = ThemeCatalog.Themes.Where(t => t.IsBuiltIn).ToList();
        builtins.Count.Should().BeGreaterThanOrEqualTo(30);
        builtins.Select(t => t.Id).Should().OnlyHaveUniqueItems();

        foreach (var theme in builtins)
        {
            theme.Name.Should().NotBeNullOrWhiteSpace();
            ThemeEngine.TryParseColor(theme.Colors.Background, out _).Should().BeTrue();
            ThemeEngine.TryParseColor(theme.Colors.Header, out _).Should().BeTrue();
            ThemeEngine.TryParseColor(theme.Colors.TextPrimary, out _).Should().BeTrue();
            ThemeEngine.TryParseColor(theme.Colors.Accent, out _).Should().BeTrue();
        }

        string assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets");
        File.Exists(Path.Combine(assetsDir, "morph_icon.mp4")).Should().BeTrue();
        File.Exists(Path.Combine(assetsDir, "easter_rabbit.mp4")).Should().BeTrue();

        using var gStream = typeof(DesktopFences.App).Assembly.GetManifestResourceStream("FluidFences.g.resources");
        gStream.Should().NotBeNull();
        using var reader = new ResourceReader(gStream!);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry entry in reader)
        {
            if (entry.Key is string key) keys.Add(key);
        }

        keys.Should().Contain("themes/tokens.baml");
        keys.Should().Contain("assets/ff%20256.ico");
        keys.Should().Contain("assets/buymeacoffeeqr.png");
    }

    [Fact]
    public void AppJsonContexts_RoundTripAllPersistedModels()
    {
        var global = new GlobalConfig { ShowTaskbarIcon = false, ThemeId = "obsidian-prism" };
        string globalJson = JsonSerializer.Serialize(global, AppJsonWriteContext.Default.GlobalConfig);
        var globalBack = JsonSerializer.Deserialize(globalJson, AppJsonReadContext.Default.GlobalConfig);
        globalBack.Should().NotBeNull();
        globalBack!.ShowTaskbarIcon.Should().BeFalse();
        globalBack.ThemeId.Should().Be("obsidian-prism");

        var fence = new FenceData { Title = "Work", Left = 120, Top = 80 };
        fence.Tabs.Add(new FenceTab { Title = "Docs", Files = [@"C:\Temp\a.txt"] });
        string fenceJson = JsonSerializer.Serialize(fence, AppJsonWriteContext.Default.FenceData);
        var fenceBack = JsonSerializer.Deserialize(fenceJson, AppJsonReadContext.Default.FenceData);
        fenceBack.Should().NotBeNull();
        fenceBack!.Title.Should().Be("Work");
        fenceBack.Tabs.Should().ContainSingle(t => t.Title == "Docs");

        List<SnapshotData> snaps = [new SnapshotData { FenceId = "f1", Left = 10, Top = 20, Width = 300, Height = 400 }];
        string snapJson = JsonSerializer.Serialize(snaps, AppJsonWriteContext.Default.ListSnapshotData);
        var snapBack = JsonSerializer.Deserialize(snapJson, AppJsonReadContext.Default.ListSnapshotData);
        snapBack.Should().ContainSingle(s => s.FenceId == "f1" && s.Width == 300);

        var theme = ThemeDefinition.Fallback;
        string themeJson = JsonSerializer.Serialize(theme, ThemeJsonWriteContext.Default.ThemeDefinition);
        var themeBack = JsonSerializer.Deserialize(themeJson, AppJsonReadContext.Default.ThemeDefinition);
        themeBack.Should().NotBeNull();
        themeBack!.Name.Should().Be(theme.Name);

        var release = JsonSerializer.Deserialize(
            """{"tag_name":"v2.4.2","assets":[{"name":"setup.exe","browser_download_url":"https://github.com/a/b"}]}""",
            AppJsonReadContext.Default.GitHubRelease);
        release.Should().NotBeNull();
        release!.TagName.Should().Be("v2.4.2");
        release.Assets.Should().ContainSingle(a => a.Name == "setup.exe");
    }

    [Fact]
    public void DesktopShellPinService_ComputeNonMinimizableStyle_ClearsMinimizeAndMaximizeBitsOnly()
    {
        const long wsCaption = 0x00C00000L;
        const long wsMinimizeBox = 0x00020000L;
        const long wsMaximizeBox = 0x00010000L;
        const long wsClipSiblings = 0x04000000L;

        long combined = wsCaption | wsMinimizeBox | wsMaximizeBox | wsClipSiblings;
        long cleaned = DesktopShellPinService.ComputeNonMinimizableStyle(combined);

        cleaned.Should().Be(wsCaption | wsClipSiblings);
    }

    [Theory]
    [InlineData(0xF020, true)]
    [InlineData(0xF021, true)]
    [InlineData(0xF02F, true)]
    [InlineData(0xF000, false)]
    [InlineData(0xF030, false)]
    [InlineData(0x0000, false)]
    public void DesktopShellPinService_IsMinimizeSysCommand_MatchesMaskedCommand(int command, bool expected)
    {
        DesktopShellPinService.IsMinimizeSysCommand(new IntPtr(command)).Should().Be(expected);
    }

    [Fact]
    public void DesktopShellPinService_SelectInsertAfterAboveDesktop_HandlesRaisedAndNormalZOrder()
    {
        nint fence1 = 1001;
        nint fence2 = 1002;
        nint app = 2001;
        nint desktop = 3001;
        HashSet<IntPtr> fences = [fence1, fence2];

        Dictionary<IntPtr, IntPtr> raisedDesktopPrev = new()
        {
            [desktop] = app,
            [app] = fence1,
            [fence1] = IntPtr.Zero
        };
        DesktopShellPinService.SelectInsertAfterAboveDesktop(
            fence1, desktop, h => raisedDesktopPrev.GetValueOrDefault(h), fences.Contains)
            .Should().BeNull();

        Dictionary<IntPtr, IntPtr> desktopTopPrev = new()
        {
            [desktop] = IntPtr.Zero,
            [app] = desktop,
            [fence1] = app
        };
        DesktopShellPinService.SelectInsertAfterAboveDesktop(
            fence1, desktop, h => desktopTopPrev.GetValueOrDefault(h), fences.Contains)
            .Should().Be(IntPtr.Zero);

        Dictionary<IntPtr, IntPtr> normalPrev = new()
        {
            [desktop] = fence2,
            [fence2] = app,
            [app] = IntPtr.Zero
        };
        DesktopShellPinService.SelectInsertAfterAboveDesktop(
            fence1, desktop, h => normalPrev.GetValueOrDefault(h), fences.Contains)
            .Should().Be(app);

        Dictionary<IntPtr, IntPtr> cyclicPrev = new()
        {
            [desktop] = fence2,
            [fence2] = desktop
        };
        DesktopShellPinService.SelectInsertAfterAboveDesktop(
            fence1, desktop, h => cyclicPrev.GetValueOrDefault(h), fences.Contains, maxWalk: 16)
            .Should().Be(IntPtr.Zero);
    }
}
