// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace IsItCooked
{
    /// <summary>One line under "What we found" on the Overview page.</summary>
    public class Finding
    {
        public int Level;      // 0 OK, 1 info, 2 warning, 3 problem
        public string Area, Title, Detail;
        /// <summary>What to do, in order: short plain-English steps the app numbers. Empty for good news.</summary>
        public List<string> Steps = new List<string>();
        /// <summary>The buttons under the steps. Nothing happens until one is clicked.</summary>
        public List<FindingAction> Actions = new List<FindingAction>();
        public Finding(int level, string area, string title, string detail) { Level = level; Area = area; Title = title; Detail = detail; }
        public string Icon { get { return Level == 0 ? "OK" : Level == 1 ? "info" : Level == 2 ? "WARN" : "PROBLEM"; } }
    }

    public enum ActionKind { OpenUrl, CopyText, OpenPage }

    /// <summary>A button under a finding: opens an official page in the browser, copies a command, or opens a page of the app.</summary>
    public class FindingAction
    {
        /// <summary>The button text, 1-3 words.</summary>
        public string Label;
        public ActionKind Kind;
        /// <summary>The https URL, the text to copy, or the page id (see <see cref="PageIds"/>).</summary>
        public string Target;

        public FindingAction() { }
        public FindingAction(string label, ActionKind kind, string target) { Label = label; Kind = kind; Target = target; }

        /// <summary>A button that opens a page of the link table.</summary>
        public static FindingAction Link(LinkEntry link) { return new FindingAction(link.Label, ActionKind.OpenUrl, link.Url); }
        public static FindingAction Copy(string label, string text) { return new FindingAction(label, ActionKind.CopyText, text); }
        public static FindingAction Page(string label, string pageId) { return new FindingAction(label, ActionKind.OpenPage, pageId); }
    }
}
