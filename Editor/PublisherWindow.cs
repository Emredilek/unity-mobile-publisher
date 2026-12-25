using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobilePublisher
{
    public sealed class PublisherWindow : EditorWindow
    {
        const string Docs = "https://github.com/Emredilek/unity-mobile-publisher#quick-start";
        static readonly Color Surface = Color32From(0x17202C), Panel = Color32From(0x202D3C),
            Accent = Color32From(0x69E4C3), Ink = Color32From(0x10242C), Text = Color32From(0xF0F5FA),
            Muted = Color32From(0xB6C5D6), Warn = Color32From(0xFFCE82), Error = Color32From(0xFF9E9A);

        static Color Color32From(uint hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);

        VisualElement form, checks;
        Label device, product, details, status, description;
        TextField repo, version, number;
        Button submit, open, next;
        Toggle reuse;
        readonly List<Button> modes = new List<Button>();
        Delivery selected;
        Platform current;
        bool running;
        string runUrl;
        ReleasePlan last;

        [MenuItem("Tools/Mobile Publisher")]
        public static void Open()
        {
            var window = GetWindow<PublisherWindow>();
            window.titleContent = new GUIContent("Mobile Publisher");
            window.minSize = new Vector2(440, 520);
            window.Show();
        }

        static T Add<T>(VisualElement parent, T child) where T : VisualElement
        {
            parent.Add(child);
            return child;
        }

        static void Pad(VisualElement item, float amount)
        {
            var s = item.style;
            s.paddingLeft = s.paddingRight = s.paddingTop = s.paddingBottom = amount;
        }

        static void Round(VisualElement item, float corner)
        {
            var s = item.style;
            s.borderBottomLeftRadius = s.borderBottomRightRadius = s.borderTopLeftRadius = s.borderTopRightRadius = corner;
        }

        static VisualElement Row(VisualElement parent)
        {
            var row = Add(parent, new VisualElement());
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            return row;
        }

        static VisualElement Block(VisualElement parent)
        {
            var box = Add(parent, new VisualElement());
            box.style.backgroundColor = Panel;
            box.style.marginBottom = 12;
            Pad(box, 14);
            Round(box, 8);
            return box;
        }

        static Label Line(VisualElement parent, string text, int size, Color color, bool bold = false)
        {
            var line = Add(parent, new Label(text));
            line.style.fontSize = size;
            line.style.color = color;
            line.style.whiteSpace = WhiteSpace.Normal;
            line.style.marginBottom = 4;
            line.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            return line;
        }

        static Button ActionButton(VisualElement parent, string title, Action click, bool grow = false)
        {
            var button = Add(parent, new Button(click) { text = title });
            var s = button.style;
            s.height = 32;
            s.fontSize = 13;
            s.unityFontStyleAndWeight = FontStyle.Bold;
            s.borderTopWidth = s.borderRightWidth = s.borderBottomWidth = s.borderLeftWidth = 0;
            s.marginLeft = 0;
            s.marginRight = 4;
            s.paddingLeft = s.paddingRight = 10;
            if (grow) s.flexGrow = 1;
            Round(button, 5);
            Tint(button, false);
            button.RegisterCallback<PointerEnterEvent>(_ => button.style.opacity = 0.84f);
            button.RegisterCallback<PointerLeaveEvent>(_ => button.style.opacity = 1f);
            return button;
        }

        static void Tint(Button button, bool primary)
        {
            button.style.color = primary ? Ink : Text;
            button.style.backgroundColor = primary ? Accent : Color32From(0x34485F);
        }

        TextField Field(VisualElement parent, string title, string key)
        {
            var column = Add(parent, new VisualElement());
            column.style.flexGrow = 1;
            column.style.flexBasis = 0;
            column.style.marginRight = 6;
            Line(column, title, 12, Muted, true);
            var field = Add(column, new TextField { name = key });
            field.style.height = 30;
            field.style.fontSize = 14;
            field.style.marginLeft = 0;
            field.RegisterValueChangedCallback(_ => Refresh());
            return field;
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            root.Clear();
            modes.Clear();
            root.style.backgroundColor = Surface;
            var scroller = Add(root, new ScrollView(ScrollViewMode.Vertical));
            scroller.style.flexGrow = 1;
            var body = Add(scroller, new VisualElement());
            Pad(body, 18);
            var header = Row(body);
            Line(header, "MOBILE PUBLISHER", 12, Accent, true).style.flexGrow = 1;
            ActionButton(header, "Guide", () => Application.OpenURL(Docs));
            ActionButton(header, "Builds", () => {
                if (Directory.Exists(MobileBuild.Root)) EditorUtility.RevealInFinder(MobileBuild.Root);
                else ShowNotification(new GUIContent("No local builds yet"));
            });
            product = Line(body, "", 23, Text, true);
            details = Line(body, "", 13, Muted);
            details.style.marginBottom = 14;
            form = Add(body, new VisualElement());
            var release = Block(form);
            device = Line(release, "", 15, Text, true);
            device.style.marginBottom = 8;
            var inputs = Row(release);
            version = Field(inputs, "Version", "version");
            number = Field(inputs, "Build number", "build");
            next = ActionButton(inputs, "Next", () => {
                number.value = MobileBuild.Next(MobileBuild.Inspect());
                Refresh();
            });
            next.style.alignSelf = Align.FlexEnd;
            reuse = Add(release, new Toggle("Reuse last build") { name = "reuse" });
            reuse.style.color = Text;
            reuse.style.marginTop = 6;
            reuse.RegisterValueChangedCallback(_ => {
                var fresh = MobileBuild.Inspect();
                version.SetValueWithoutNotify(reuse.value && last != null ? last.Version : fresh.Version);
                number.SetValueWithoutNotify(reuse.value && last != null ? last.Build : MobileBuild.Next(fresh));
                Refresh();
            });
            var delivery = Block(form);
            Line(delivery, "Destination", 15, Text, true);
            var choices = Row(delivery);
            foreach (Delivery m in Enum.GetValues(typeof(Delivery)))
            {
                var button = ActionButton(choices, m == Delivery.Local ? "Local" :
                    m == Delivery.Verify ? "Check signing" : "Test upload", () => { selected = m; Refresh(); }, true);
                button.name = "mode-" + m;
                modes.Add(button);
            }
            description = Line(delivery, "", 13, Muted);
            description.style.marginTop = 8;
            repo = Field(delivery, "Private GitHub repository", "repository");
            repo.SetValueWithoutNotify(EditorPrefs.GetString(MobileBuild.Pref + "repo", ""));
            repo.RegisterValueChangedCallback(evt => {
                if (ReleasePlan.ValidRepo(evt.newValue.Trim()) || evt.newValue == "")
                    EditorPrefs.SetString(MobileBuild.Pref + "repo", evt.newValue.Trim());
            });
            checks = Add(form, new VisualElement());
            checks.style.marginBottom = 8;
            submit = ActionButton(form, "", Execute);
            submit.name = "submit";
            submit.style.height = 42;
            submit.style.fontSize = 15;
            Tint(submit, true);
            status = Line(body, "", 13, Muted);
            status.style.marginTop = 8;
            open = ActionButton(body, "View GitHub Actions", () => Application.OpenURL(runUrl));
            open.style.display = DisplayStyle.None;
            ResetPlan();
        }

        void ResetPlan()
        {
            var plan = MobileBuild.Inspect();
            current = plan.Target;
            version.SetValueWithoutNotify(plan.Version ?? "");
            number.SetValueWithoutNotify(plan.Target == Platform.Other ? "" : MobileBuild.Next(plan));
            reuse.SetValueWithoutNotify(false);
            Refresh();
        }

        void OnFocus()
        {
            if (submit == null || running || !this) return;
            if (current != MobileBuild.Inspect().Target) ResetPlan();
            else Refresh();
        }

        void OnEnable()
        {
            EditorApplication.playModeStateChanged += PlayModeChanged;
            EditorApplication.projectChanged += OnFocus;
        }

        void OnDisable()
        {
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            EditorApplication.projectChanged -= OnFocus;
        }

        void PlayModeChanged(PlayModeStateChange _) => OnFocus();

        ReleasePlan ReadPlan()
        {
            var p = MobileBuild.Inspect();
            bool same = last != null && p.Target == last.Target && p.Identifier == last.Identifier &&
                (p.Target == Platform.IOS ? Directory.Exists(last.Player) : File.Exists(last.Player));
            bool allowed = selected != Delivery.Local && same;
            if (!allowed && reuse.value)
            {
                reuse.SetValueWithoutNotify(false);
                number.SetValueWithoutNotify(MobileBuild.Next(p));
                version.SetValueWithoutNotify(p.Version);
            }
            reuse.style.display = allowed ? DisplayStyle.Flex : DisplayStyle.None;
            if (reuse.value)
            {
                p.SignedAndroid = last.SignedAndroid;
                p.Scenes = last.Scenes;
            }
            p.Reuse = reuse.value;
            p.Version = version.value.Trim();
            p.Build = number.value.Trim();
            p.Mode = selected;
            p.Repository = repo.value.Trim();
            p.HasToken = p.Remote && Transfer.HasClient;
            return p;
        }

        void Refresh()
        {
            if (submit == null || running) return;
            var plan = ReadPlan();
            bool ios = plan.Target == Platform.IOS;
            product.text = Application.productName;
            details.text = plan.Target == Platform.Other ? "No mobile target selected" : plan.Identifier;
            device.text = (ios ? "iOS  /  Xcode" : plan.Target == Platform.Android ?
                "Android  /  AAB" : "Build target  /  " + EditorUserBuildSettings.activeBuildTarget) +
                "     •     " + plan.Scenes.Length + (plan.Scenes.Length == 1 ? " scene" : " scenes");
            for (int i = 0; i < modes.Count; i++) Tint(modes[i], i == (int)selected);
            repo.parent.style.display = plan.Remote ? DisplayStyle.Flex : DisplayStyle.None;
            description.text = !plan.Remote ? "Keep the output in Builds/MobilePublisher. No network request." :
                plan.Mode == Delivery.Verify ? "Send the build to a private runner to check signing. No store upload." :
                "Send to " + plan.Destination + " via GitHub Actions. Requires confirmation.";
            next.SetEnabled(!plan.Reuse && plan.Target != Platform.Other);
            number.SetEnabled(!plan.Reuse);
            version.SetEnabled(!plan.Reuse);
            checks.Clear();
            var issues = plan.Problems().ToArray();
            if (issues.Length == 0)
            {
                Line(checks, plan.Remote ? "Local checks passed. GitHub will be checked before transfer." :
                    "Ready to build locally", 13, Accent, true);
                if (!plan.Remote && !plan.SignedAndroid && !ios)
                    Line(checks, "Use a custom upload keystore before sending to Play.", 13, Warn);
            }
            foreach (var issue in issues) Line(checks, "•  " + issue, 13, Warn);
            submit.text = !plan.Remote ? (ios ? "Export Xcode project" : plan.Target == Platform.Android ?
                "Build Android App Bundle" : "Build locally") : plan.Mode == Delivery.Verify ?
                (plan.Reuse ? "Check existing build" : "Build and check signing") : "Send to " + plan.Destination;
            submit.SetEnabled(issues.Length == 0);
        }

        void Note(string message)
        {
            if (!this) return;
            status.text = message;
            status.style.color = Muted;
        }

        async void Execute()
        {
            if (running) return;
            var plan = ReadPlan();
            if (plan.Problems().Any()) { Refresh(); return; }
            if (plan.Remote && !EditorUtility.DisplayDialog("Mobile Publisher",
                plan.Destination + "\n" + plan.Identifier + "  " + plan.Version + " (" + plan.Build + ")\n\n" +
                (plan.Target == Platform.IOS ? "The Xcode export includes game code and assets." :
                    "The signed bundle contains game assets.") +
                " A temporary draft will be sent to " + plan.Repository +
                ". Only use a trusted private repository. GitHub runner charges may apply.",
                plan.Mode == Delivery.Upload ? "Confirm test upload" : "Check signing", "Cancel")) return;
            GitHubDelivery remote = null;
            running = true;
            form.SetEnabled(false);
            open.style.display = DisplayStyle.None;
            EditorApplication.LockReloadAssemblies();
            try
            {
                if (plan.Remote)
                {
                    Note("Checking private repository and workflow…");
                    string token = await Task.Run(Transfer.Token);
                    remote = new GitHubDelivery(plan.Repository, token);
                    await remote.Check(plan);
                }
                if (!this) throw new OperationCanceledException("Window closed before transfer.");
                if (!plan.Reuse)
                {
                    var fresh = MobileBuild.Inspect();
                    if (fresh.Busy || fresh.Identifier != plan.Identifier || fresh.Target != plan.Target ||
                        !fresh.Scenes.SequenceEqual(plan.Scenes))
                        throw new InvalidOperationException("Build settings changed. Review and try again.");
                    Note("Building in Unity…");
                    MobileBuild.Build(plan);
                    last = plan;
                }
                if (remote == null) Note("Saved " + plan.Player);
                else
                {
                    runUrl = await remote.Deliver(plan, Note);
                    Note("Workflow queued for " + plan.Destination + ". Follow the run to confirm its result.");
                    if (this) open.style.display = DisplayStyle.Flex;
                }
                if (this) status.style.color = Accent;
            }
            catch (Exception error)
            {
                Note(error.Message);
                if (this) status.style.color = Error;
            }
            finally
            {
                remote?.Dispose();
                running = false;
                EditorApplication.UnlockReloadAssemblies();
                if (this) { form.SetEnabled(true); ResetPlan(); }
            }
        }
    }
}
