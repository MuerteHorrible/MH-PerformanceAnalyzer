using System;
using System.Collections.Generic;
using TMPro;
using UI.Builder;
using UI.Common;
using UnityEngine;

namespace MHPerformanceAnalyzer
{
    internal static class PrefsUi
    {
        public const float LabelColumn = 150f;      // the game's DefaultFieldLabelWidth; never change FieldLabelWidth in the Mods tab
        public const int MaxLabelChars = 20;        // fits the column at full size (the game's longest is 21)
        public const float ShortFieldWidth = 80f;   // times, codes, small numbers
        public const float GroupSpace = 8f;
        public const float CardEndSpace = 16f;

        private static bool warned;

        public static IConfigurableElement? Row(UIPanelBuilder b, string label, RectTransform control, string tip)
        {
            try
            {
                IConfigurableElement field = b.AddField(label, control);
                FixLabel(field, label);
                field.Tooltip(label, tip);
                return field;
            }
            catch (Exception ex)
            {
                Warn(ex, "a settings row failed to draw");
                return null;
            }
        }

        public static IConfigurableElement? Toggle(UIPanelBuilder b, string label, Func<bool> get, Action<bool> set, string tip)
            => Row(b, label, b.AddToggle(get, set), tip);

        // live runs while dragging (preview, no saving); commit on release.
        public static IConfigurableElement? Slider(UIPanelBuilder b, string label, Func<float> get, Func<float, string> text,
            Action<float> live, Action<float> commit, float step, float min, float max, string tip)
            => Row(b, label, b.AddSliderQuantized(get, () => text(get()), live, step, min, max, commit), tip);

        public static IConfigurableElement? Choice(UIPanelBuilder b, string label, List<string> options, int index, Action<int> pick, string tip)
            => Row(b, label, b.AddDropdown(options, Math.Max(0, Math.Min(options.Count - 1, index)), pick), tip);

        // 80 px text field for times and codes; apply returns false for a bad value; badValue has {0} for the text.
        public static IConfigurableElement? Short(UIPanelBuilder b, string label, string value, Func<string, bool> apply,
            string placeholder, int limit, Func<char, bool> allowed, string badValue, string tip)
        {
            RectTransform row = b.HStack(h =>
            {
                RectTransform field = h.AddInputField(value, text =>
                {
                    if (!apply(text ?? "")) Toast.Present(string.Format(badValue, text));
                    b.Rebuild();
                }, placeholder, limit);
                TMP_InputField? input = field.GetComponent<TMP_InputField>();
                if (input != null) input.onValidateInput = (_, _, c) => allowed(c) ? c : '\0';
                field.Width(ShortFieldWidth);
                h.Spacer();
            });
            return Row(b, label, row, tip);
        }

        public static IConfigurableElement? Time(UIPanelBuilder b, string label, string value, Func<string, bool> apply, string tip)
            => Short(b, label, value, apply, "HH:MM", 5, c => (c >= '0' && c <= '9') || c == ':',
                "\"{0}\" is not a time: use HH:MM, for example 19:00.", tip);

        public static IConfigurableElement? Text(UIPanelBuilder b, string label, string value, Action<string> apply,
            string placeholder, int limit, string tip)
            => Row(b, label, b.AddInputField(value, text => { apply(text ?? ""); b.Rebuild(); }, placeholder, limit), tip);

        public static IConfigurableElement? Info(UIPanelBuilder b, string label, string value, string tip)
            => Row(b, label, b.AddLabel(value), tip);

        public static IConfigurableElement? Button(UIPanelBuilder b, string label, string text, Action click, string tip)
            => Row(b, label, b.AddButtonCompact(text, click).RectTransform, tip);

        public static void Group(UIPanelBuilder b, string title)
        {
            b.Spacer(GroupSpace);
            b.AddLabel("<b>" + title + "</b>");
        }

        public static void Note(UIPanelBuilder b, string text) => b.AddLabel("<style=Footnote>" + text + "</style>");

        public static void End(UIPanelBuilder b, Action? reset, string modName)
        {
            if (reset != null)
            {
                Button(b, "Defaults", "Reset", () => { reset(); b.Rebuild(); },
                    "Puts every " + modName + " setting on this card back to its default. Placed items and their own windows are not changed.");
            }
            b.Spacer(CardEndSpace);
        }

        // Labels never shrink: full game size, wrapped onto a taller row if too long (and logged, so it gets shortened).
        private static void FixLabel(IConfigurableElement field, string label)
        {
            TMP_Text? text = field.RectTransform.Find("Label")?.GetComponent<TMP_Text>();
            if (text == null) return;
            float size = text.fontSizeMax;
            text.enableAutoSizing = false;
            text.fontSize = size;
            text.textWrappingMode = TextWrappingModes.Normal;
            text.overflowMode = TextOverflowModes.Overflow;
            string shown = (text.fontStyle & FontStyles.UpperCase) != 0 ? label.ToUpperInvariant() : label;
            if (text.GetPreferredValues(shown, LabelColumn - 4f, 0f).y <= size * 1.6f) return;
            Warn(null, "label too long for the column, shorten it: \"" + label + "\"");
            text.margin = new Vector4(0f, 4f, 0f, 4f);
            text.verticalAlignment = VerticalAlignmentOptions.Middle;
            var element = field.RectTransform.GetComponent<UnityEngine.UI.LayoutElement>();
            if (element != null) element.minHeight = Math.Max(element.minHeight, 44f);
        }

        private static void Warn(Exception? ex, string message)
        {
            if (warned) return;
            warned = true;
            ModEntryPoint.Log?.Warning("MH Performance Analyzer: Preferences card: " + message + (ex != null ? ": " + ex.Message : ""));
        }
    }
}
