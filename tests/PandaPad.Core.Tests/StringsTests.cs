using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PandaPad.Core.Model;
using Xunit;

namespace PandaPad.Core.Tests
{
    public class StringsTests
    {
        private static string RepoRoot()
        {
            var dir = AppDomain.CurrentDomain.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "PandaPad.sln")))
                dir = Path.GetDirectoryName(dir);
            return dir ?? throw new InvalidOperationException("repo root not found");
        }

        [Fact]
        public void English_and_German_have_the_same_keys()
        {
            var en = PandaPad.Localization.Strings.English.Keys.OrderBy(k => k).ToList();
            var de = PandaPad.Localization.Strings.German.Keys.OrderBy(k => k).ToList();
            Assert.Equal(en, de);
            Assert.All(PandaPad.Localization.Strings.German, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
        }

        [Fact]
        public void Every_key_used_in_the_app_is_defined()
        {
            string app = Path.Combine(RepoRoot(), "src", "PandaPad");
            var used = Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories)
                .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml")) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"Loc\.(?:T|F)\(""([A-Za-z0-9.]+)""|\{l:T ([A-Za-z0-9.]+)\}").Cast<Match>())
                .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
                .Distinct()
                .ToList();
            used.RemoveAll(k => k.EndsWith("."));
            used.AddRange(Inputs.All.Select(i => "Input." + i));
            used.AddRange(Enum.GetNames(typeof(PandaPad.Core.Keys.KeyCategory)).Select(n => "KeyCat." + n));
            used.AddRange(PandaPad.Core.Keys.ActionCatalog.Media.Select(m => "MediaGroup." + m.Group));
            string validator = File.ReadAllText(Path.Combine(RepoRoot(), "src", "PandaPad.Core", "Validation", "ProfileValidator.cs"));
            used.AddRange(Regex.Matches(validator, @"IssueSeverity\.\w+, ""(\w+)""").Cast<Match>().Select(m => "Issue." + m.Groups[1].Value));
            var missing = used.Where(k => !PandaPad.Localization.Strings.English.ContainsKey(k)).ToList();
            Assert.Empty(missing);
        }

        [Fact]
        public void Format_placeholders_match_between_languages()
        {
            foreach (var kv in PandaPad.Localization.Strings.English)
            {
                var a = Regex.Matches(kv.Value, @"\{\d\}").Cast<Match>().Select(m => m.Value).OrderBy(x => x);
                var b = Regex.Matches(PandaPad.Localization.Strings.German[kv.Key], @"\{\d\}").Cast<Match>().Select(m => m.Value).OrderBy(x => x);
                Assert.True(a.SequenceEqual(b), kv.Key);
            }
        }
    }
}
