using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace NormalMapDraw.UI
{
    public enum ShellLocale
    {
        SimplifiedChinese = 0,
        English = 1,
    }

    [RequireComponent(typeof(UIDocument))]
    public sealed class NormalMapDrawShellController : MonoBehaviour
    {
        private const string TabletClass = "nmd-layout-tablet";
        private const string PhoneClass = "nmd-layout-phone-landscape";
        private const string PortraitClass = "nmd-layout-portrait";
        private const string MaterialsOpenClass = "nmd-mobile-materials-open";
        private const string InspectorOpenClass = "nmd-mobile-inspector-open";
        private readonly Dictionary<TextElement, string> _fallbackText = new();
        private readonly Dictionary<VisualElement, string> _fallbackTooltips = new();
        private VisualElement _shell;
        private int _lastWidth;
        private int _lastHeight;

        public ShellLocale Locale { get; private set; }

        private void OnEnable()
        {
            VisualElement root = GetComponent<UIDocument>().rootVisualElement;
            _shell = root.Q<VisualElement>("nmd-shell");
            if (_shell == null)
            {
                Debug.LogError("NormalMapDrawShell.uxml is missing the nmd-shell root element.");
                enabled = false;
                return;
            }

            CacheLocalizationFallbacks(root);
            Locale = IsChineseSystemLanguage() ? ShellLocale.SimplifiedChinese : ShellLocale.English;
            ApplyLocale(Locale);
            BindMobileTabs(root);
            RefreshLayout(force: true);
        }

        private void Update() => RefreshLayout(force: false);

        public void ApplyLocale(ShellLocale locale)
        {
            Locale = locale;
            foreach (KeyValuePair<TextElement, string> item in _fallbackText)
            {
                item.Key.text = SelectLocalizedFallback(item.Value, locale);
            }

            foreach (KeyValuePair<VisualElement, string> item in _fallbackTooltips)
            {
                item.Key.tooltip = SelectLocalizedFallback(item.Value, locale);
            }
        }

        public string GetLocalizationKey(VisualElement element)
            => element == null || string.IsNullOrEmpty(element.name) ? string.Empty : "ui." + element.name;

        private void CacheLocalizationFallbacks(VisualElement root)
        {
            _fallbackText.Clear();
            _fallbackTooltips.Clear();
            root.Query<TextElement>().ForEach(element =>
            {
                if (!string.IsNullOrEmpty(element.name)) _fallbackText[element] = element.text ?? string.Empty;
                if (!string.IsNullOrEmpty(element.tooltip)) _fallbackTooltips[element] = element.tooltip;
            });
            root.Query<VisualElement>().ForEach(element =>
            {
                if (!string.IsNullOrEmpty(element.name) && !string.IsNullOrEmpty(element.tooltip))
                {
                    _fallbackTooltips[element] = element.tooltip;
                }
            });
        }

        private void BindMobileTabs(VisualElement root)
        {
            root.Q<Button>("nmd-mobile-materials")?.RegisterCallback<ClickEvent>(_ => OpenMobilePanel(MaterialsOpenClass));
            root.Q<Button>("nmd-mobile-viewport")?.RegisterCallback<ClickEvent>(_ => OpenMobilePanel(string.Empty));
            root.Q<Button>("nmd-mobile-inspector")?.RegisterCallback<ClickEvent>(_ => OpenMobilePanel(InspectorOpenClass));
        }

        private void OpenMobilePanel(string panelClass)
        {
            _shell.EnableInClassList(MaterialsOpenClass, panelClass == MaterialsOpenClass);
            _shell.EnableInClassList(InspectorOpenClass, panelClass == InspectorOpenClass);
            if (panelClass == MaterialsOpenClass) _shell.Q<VisualElement>("nmd-material-panel")?.BringToFront();
            if (panelClass == InspectorOpenClass) _shell.Q<VisualElement>("nmd-inspector-panel")?.BringToFront();
        }

        private void RefreshLayout(bool force)
        {
            int width = Screen.width;
            int height = Screen.height;
            if (!force && width == _lastWidth && height == _lastHeight) return;
            _lastWidth = width;
            _lastHeight = height;
            bool portrait = height > width;
            bool phone = !portrait && width < 1180;
            _shell.EnableInClassList(PortraitClass, portrait);
            _shell.EnableInClassList(PhoneClass, phone);
            _shell.EnableInClassList(TabletClass, !portrait && !phone);
            if (portrait) _shell.Q<VisualElement>("nmd-portrait-overlay")?.BringToFront();
            if (!phone) OpenMobilePanel(string.Empty);
        }

        private static string SelectLocalizedFallback(string text, ShellLocale locale)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int separator = text.IndexOf(" / ", StringComparison.Ordinal);
            if (separator < 0) return text;
            return locale == ShellLocale.SimplifiedChinese
                ? text.Substring(0, separator).Trim()
                : text.Substring(separator + 3).Trim();
        }

        private static bool IsChineseSystemLanguage()
            => Application.systemLanguage == SystemLanguage.Chinese
                || Application.systemLanguage == SystemLanguage.ChineseSimplified;
    }
}
