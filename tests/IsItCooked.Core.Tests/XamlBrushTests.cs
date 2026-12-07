// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>The window's XAML, read as text: the app has no tests of its own.</summary>
    [TestClass]
    public class XamlBrushTests
    {
        static string AppFolder()
        {
            for (var dir = new DirectoryInfo(System.AppDomain.CurrentDomain.BaseDirectory); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "IsItCooked.sln"))) return Path.Combine(dir.FullName, "src", "IsItCooked.App");
            return null;
        }

        /// <summary>
        /// WPF freezes a brush set directly in a template or style, and a theme change then fails to recolour it ("Cannot set
        /// a property on object '#FFF0B232' because it is in a read-only state"). There they go through a binding.
        /// </summary>
        [TestMethod]
        public void BrandBrushesInTemplatesAndStylesGoThroughABinding()
        {
            string app = AppFolder();
            if (app == null) Assert.Inconclusive("The source folder isn't next to the test build.");
            var blocks = new Regex(@"<(DataTemplate|ControlTemplate|HierarchicalDataTemplate|ItemsPanelTemplate|Style)\b[\s\S]*?</\1>");
            var direct = new Regex(@"(?<!Source=)\{x:Static\s+\w+:Brand\.\w+\}");
            var bad = Directory.GetFiles(app, "*.xaml", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                .SelectMany(f => blocks.Matches(File.ReadAllText(f)).Cast<Match>()
                    .SelectMany(b => direct.Matches(b.Value).Cast<Match>().Select(m => Path.GetFileName(f) + ": " + m.Value)))
                .ToList();
            Assert.AreEqual(0, bad.Count, string.Join(" | ", bad));
            Assert.IsTrue(Directory.GetFiles(app, "AutoexecTab.xaml", SearchOption.AllDirectories).Length == 1, "read the wrong folder");
        }
    }
}
