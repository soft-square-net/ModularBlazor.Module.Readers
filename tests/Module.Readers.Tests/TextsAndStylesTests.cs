using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;

namespace soft.square.net.Module.Readers.Tests;

/// <summary>
/// Arabic and English: every text the module shows has an Arabic entry (the keys are the English texts, so English
/// needs no file), and the file ships inside the module. RTL and the theme: the stylesheet uses logical sides only and
/// theme tokens for colours.
/// </summary>
public partial class TextsAndStylesTests
{
    private static readonly string ModuleDir = Path.Combine(RepoRoot(), "src", "Module.Readers");

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ModularBlazor.Module.Readers.slnx"))) return dir.FullName;
        throw new InvalidOperationException("The repository root (ModularBlazor.Module.Readers.slnx) was not found.");
    }

    private static IEnumerable<string> Sources(string pattern) =>
        Directory.EnumerateFiles(ModuleDir, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static Dictionary<string, string> Arabic() =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(ModuleDir, "i18n", "ar.json")))!;

    /// <summary>L["..."] in the sources, plus the menu's titles.</summary>
    private static IReadOnlyList<string> Keys()
    {
        var keys = new List<string>();
        foreach (var file in Sources("*.razor").Concat(Sources("*.cs")))
            keys.AddRange(LocalizedText().Matches(File.ReadAllText(file)).Select(m => Regex.Unescape(m.Groups[1].Value)));

        var assembly = typeof(ReadersPageBase).Assembly;
        keys.AddRange(assembly.GetCustomAttributes<MenuLinkAttribute>().Select(a => a.Title));
        keys.AddRange(assembly.GetCustomAttributes<MenuGroupAttribute>().Select(a => a.Title));
        keys.Add(assembly.GetCustomAttribute<ClientModuleAttribute>()!.NavTitle!);
        return [.. keys.Where(k => !string.IsNullOrEmpty(k) && k != "English text").Distinct()];
    }

    [GeneratedRegex(@"\bL\[""((?:[^""\\]|\\.)*)""")]
    private static partial Regex LocalizedText();

    [Fact]
    public void Every_text_has_an_arabic_translation()
    {
        var arabic = Arabic();
        var keys = Keys();

        keys.Count.ShouldBeGreaterThan(50);
        keys.Where(k => !arabic.ContainsKey(k)).ShouldBeEmpty();
    }

    [Fact]
    public void No_translation_is_left_over()
    {
        var keys = Keys().ToHashSet(StringComparer.Ordinal);

        Arabic().Keys.Where(k => k != "$comment" && !keys.Contains(k)).ShouldBeEmpty();
    }

    [Fact]
    public void Translations_keep_their_placeholders()
    {
        foreach (var (key, text) in Arabic().Where(e => e.Key != "$comment"))
        {
            var expected = Placeholder().Matches(key).Select(m => m.Value).Order().ToList();
            Placeholder().Matches(text).Select(m => m.Value).Order().ToList().ShouldBe(expected, $"\"{key}\"");
            text.ShouldNotBeNullOrWhiteSpace(key);
        }
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex Placeholder();

    [Fact]
    public void The_arabic_file_ships_inside_the_module()
    {
        using var stream = typeof(ReadersPageBase).Assembly.GetManifestResourceStream("i18n/ar.json");

        stream.ShouldNotBeNull();
        using var reader = new StreamReader(stream);
        JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadToEnd())!.ShouldContainKey("Send as breaking");
    }

    [Fact]
    public void The_stylesheet_mirrors_in_rtl_and_takes_its_colours_from_the_theme()
    {
        var css = File.ReadAllText(Path.Combine(ModuleDir, "wwwroot", "readers.css"));

        PhysicalSide().Matches(css).Select(m => m.Value).ShouldBeEmpty();
        HexColour().Matches(css).Select(m => m.Value).ShouldBeEmpty();
        RawColourFunction().Matches(css).Select(m => m.Value).ShouldBeEmpty();
        Regex.Matches(css, @"var\(--(?!mud-)[\w-]+").Select(m => m.Value).ShouldBeEmpty();
    }

    [GeneratedRegex(@"(?:(?:margin|padding|border)-(?:left|right)|(?<![-\w])(?:left|right)\s*:|text-align\s*:\s*(?:left|right)|float\s*:\s*(?:left|right))")]
    private static partial Regex PhysicalSide();

    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b")]
    private static partial Regex HexColour();

    [GeneratedRegex(@"\b(?:rgba?|hsla?)\((?!\s*var\()")]
    private static partial Regex RawColourFunction();

    [Fact]
    public void The_menu_follows_the_permissions_and_marks_one_link_at_a_time()
    {
        var links = typeof(ReadersPageBase).Assembly.GetCustomAttributes<MenuLinkAttribute>().ToList();

        links.Select(l => (l.Href, string.Join(',', l.Permissions ?? [])))
            .ShouldBe([("readers/export", "readers.read"), ("readers/settings", "readers.admin")], ignoreOrder: true);
        links.Where(a => links.Any(b => b.Href.StartsWith(a.Href + "/", StringComparison.Ordinal))).ShouldBeEmpty();
    }
}
