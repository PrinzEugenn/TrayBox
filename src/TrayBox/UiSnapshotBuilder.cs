using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TrayBoxFluent;

// A complete description of one UI frame. The host fills this in from the
// live engine / layout / settings state; the builder turns it into the JSON
// shape declared by ui/src/bridge/types.ts.
internal sealed class UiSnapshotInput
{
    internal string View = "Box";
    internal bool Organizing;
    internal bool IsPublicBuild;
    internal int TotalBoxedCount;
    internal List<BoxGroupInput> Groups = new List<BoxGroupInput>();
    internal string Status = "";
    internal bool CanUndo;
    internal AppearanceSettings Appearance;
    internal bool ResolvedDark;
    internal bool StartupEnabled;
    internal bool HighContrast;
    internal bool AnimationsEnabled;
    internal IconsViewInput IconsView;
    internal int? GroupEditorErrorRequestId;
    internal string GroupEditorErrorMessage;
    internal int? GroupEditorClosedRequestId;
}

internal sealed class BoxGroupInput
{
    internal string Id = "";
    internal string Name = "";
    internal string RawName = "";
    internal bool IsDefault;
    internal int Index;
    internal bool CanMoveUp;
    internal bool CanMoveDown;
    internal List<TrayItem> Items = new List<TrayItem>();

    // Explicit layout keys keyed by TrayItem.Key. The box layout identifies a
    // tile by SelectionIdentity when one exists (see MainWindow.LayoutKey), so
    // callers that already resolved that value can record it here. Missing
    // entries fall back to SelectionIdentity ?? Key.
    internal Dictionary<string, string> LayoutKeys = new Dictionary<string, string>(StringComparer.Ordinal);

    internal string LayoutKeyFor(TrayItem item)
    {
        if (item == null) return "";
        string layoutKey;
        if (!String.IsNullOrEmpty(item.Key) && LayoutKeys != null &&
            LayoutKeys.TryGetValue(item.Key, out layoutKey) && !String.IsNullOrEmpty(layoutKey))
        {
            return layoutKey;
        }
        return DefaultLayoutKey(item);
    }

    internal static string DefaultLayoutKey(TrayItem item)
    {
        if (item == null) return "";
        if (!String.IsNullOrEmpty(item.SelectionIdentity)) return item.SelectionIdentity;
        return item.Key ?? "";
    }

    internal void AddItem(TrayItem item, string layoutKey = null)
    {
        if (item == null) return;
        Items.Add(item);
        if (!String.IsNullOrEmpty(layoutKey) && !String.IsNullOrEmpty(item.Key)) LayoutKeys[item.Key] = layoutKey;
    }
}

internal sealed class IconsViewInput
{
    internal List<TrayItem> Collected = new List<TrayItem>();
    internal List<(string Key, string Label, string Path)> Offline = new List<(string, string, string)>();
    internal List<TrayItem> Available = new List<TrayItem>();
    internal List<(string Id, string Label, string Detail, string Source)> Unavailable = new List<(string, string, string, string)>();
    internal bool Inspecting;
    internal bool InspectFailed;
}

internal sealed class UiSnapshotBuilder
{
    private int rev;
    private readonly Dictionary<string, (ulong Fingerprint, int Version)> iconVersions =
        new Dictionary<string, (ulong, int)>(StringComparer.Ordinal);
    private string cachedTextsLanguageTag;
    private Dictionary<string, object> cachedTexts;

    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    // Called after a WebView2 reload / page reload. Clearing the cache makes
    // the next frame re-send every icon's Base64 URL to the fresh page.
    internal void ResetIconCache()
    {
        iconVersions.Clear();
    }

    internal string BuildMainStateJson(UiSnapshotInput input)
    {
        if (input == null) throw new ArgumentNullException("input");

        // Encoding first keeps every tile's iconVersion in sync with the
        // iconUpdates emitted by this same frame.
        Dictionary<string, object> iconUpdates = BuildIconUpdates(input);

        var root = new Dictionary<string, object>(StringComparer.Ordinal);
        root["type"] = "state";
        root["rev"] = ++rev;
        root["view"] = String.IsNullOrEmpty(input.View) ? "Box" : input.View;
        root["organizing"] = input.Organizing;
        root["isPublicBuild"] = input.IsPublicBuild;
        root["totalBoxedCount"] = input.TotalBoxedCount;
        root["groups"] = BuildGroups(input.Groups);
        root["status"] = input.Status ?? "";
        root["canUndo"] = input.CanUndo;
        root["appearance"] = BuildAppearance(input);
        root["texts"] = GetCachedTexts();
        if (input.IconsView != null) root["iconsView"] = BuildIconsView(input.IconsView);
        root["iconUpdates"] = iconUpdates;
        root["groupEditorError"] = input.GroupEditorErrorRequestId.HasValue
            ? (object)new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["requestId"] = input.GroupEditorErrorRequestId.Value,
                ["message"] = input.GroupEditorErrorMessage ?? ""
            }
            : null;
        if (input.GroupEditorClosedRequestId.HasValue)
            root["groupEditorClosed"] = input.GroupEditorClosedRequestId.Value;

        return JsonSerializer.Serialize(root, JsonOptions);
    }

    internal static string BuildDragFrameJson(bool active, string mode, double clientX, double clientY, bool inside, bool organizing)
    {
        var payload = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["type"] = "dragFrame",
            ["active"] = active,
            ["mode"] = String.IsNullOrEmpty(mode) ? "collect" : mode,
            ["clientX"] = clientX,
            ["clientY"] = clientY,
            ["inside"] = inside,
            ["organizing"] = organizing
        };
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    internal static string BuildQuickMenuStateJson(int rev, int openSeq, bool dark, bool acrylic, int opacity, bool highContrast, bool animationsEnabled)
    {
        var payload = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["type"] = "quickMenuState",
            ["rev"] = rev,
            ["openSeq"] = openSeq,
            ["dark"] = dark,
            ["acrylic"] = acrylic,
            ["opacity"] = opacity,
            ["highContrast"] = highContrast,
            ["animationsEnabled"] = animationsEnabled,
            ["languageTag"] = TrayText.LanguageTag,
            ["texts"] = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["openTrayBox"] = TrayText.TextFor(TextKey.OpenTrayBox),
                ["settings"] = TrayText.TextFor(TextKey.Settings),
                ["refreshTrayIcons"] = TrayText.TextFor(TextKey.RefreshTrayIcons),
                ["exitAndRestore"] = TrayText.TextFor(TextKey.ExitAndRestore)
            }
        };
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    internal static string BuildTestQueryJson(string id, string query, string arg)
    {
        var payload = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["type"] = "testQuery",
            ["id"] = id ?? "",
            ["query"] = query ?? ""
        };
        if (arg != null) payload["arg"] = arg;
        return JsonSerializer.Serialize(payload, JsonOptions);
    }

    private List<object> BuildGroups(List<BoxGroupInput> groups)
    {
        var result = new List<object>();
        if (groups == null) return result;
        foreach (BoxGroupInput group in groups)
        {
            if (group == null) continue;
            var tiles = new List<object>();
            if (group.Items != null)
            {
                foreach (TrayItem item in group.Items)
                {
                    if (item == null) continue;
                    tiles.Add(new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["key"] = group.LayoutKeyFor(item),
                        ["itemKey"] = item.Key ?? "",
                        ["label"] = item.Label(TrayText.TextFor(TextKey.Application)),
                        ["iconVersion"] = IconVersionFor(item)
                    });
                }
            }
            result.Add(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = group.Id ?? "",
                ["name"] = group.Name ?? "",
                ["rawName"] = group.RawName ?? "",
                ["isDefault"] = group.IsDefault,
                ["index"] = group.Index,
                ["canMoveUp"] = group.CanMoveUp,
                ["canMoveDown"] = group.CanMoveDown,
                ["tiles"] = tiles
            });
        }
        return result;
    }

    private Dictionary<string, object> BuildIconsView(IconsViewInput view)
    {
        var offline = new List<object>();
        if (view.Offline != null)
        {
            foreach (var entry in view.Offline)
            {
                offline.Add(new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["key"] = entry.Key ?? "",
                    ["label"] = entry.Label ?? "",
                    ["path"] = entry.Path ?? ""
                });
            }
        }

        var unavailable = new List<object>();
        if (view.Unavailable != null)
        {
            foreach (var entry in view.Unavailable)
            {
                unavailable.Add(new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["id"] = entry.Id ?? "",
                    ["label"] = entry.Label ?? "",
                    ["detail"] = entry.Detail ?? "",
                    ["source"] = entry.Source ?? ""
                });
            }
        }

        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["collected"] = BuildIconRows(view.Collected, true),
            ["offline"] = offline,
            ["available"] = BuildIconRows(view.Available, false),
            ["unavailable"] = unavailable,
            ["inspecting"] = view.Inspecting,
            ["inspectFailed"] = view.InspectFailed
        };
    }

    private List<object> BuildIconRows(List<TrayItem> items, bool boxed)
    {
        var rows = new List<object>();
        if (items == null) return rows;
        foreach (TrayItem item in items)
        {
            if (item == null) continue;
            rows.Add(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["key"] = item.Key ?? "",
                ["label"] = item.Label(TrayText.TextFor(TextKey.Application)),
                ["boxed"] = boxed,
                ["iconVersion"] = IconVersionFor(item)
            });
        }
        return rows;
    }

    private static Dictionary<string, object> BuildAppearance(UiSnapshotInput input)
    {
        AppearanceSettings appearance = input.Appearance ?? new AppearanceSettings();
        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["theme"] = appearance.Theme ?? "system",
            ["resolvedDark"] = input.ResolvedDark,
            ["language"] = appearance.Language ?? "system",
            ["languageTag"] = TrayText.LanguageTag,
            ["boxIconSize"] = appearance.BoxIconSize,
            ["showBoxIconNames"] = appearance.ShowBoxIconNames,
            ["acrylic"] = appearance.Acrylic,
            ["opacity"] = appearance.Opacity,
            ["startupEnabled"] = input.StartupEnabled,
            ["highContrast"] = input.HighContrast,
            ["animationsEnabled"] = input.AnimationsEnabled
        };
    }

    private Dictionary<string, object> GetCachedTexts()
    {
        string tag = TrayText.LanguageTag;
        if (cachedTexts == null || !String.Equals(cachedTextsLanguageTag, tag, StringComparison.Ordinal))
        {
            cachedTexts = BuildTexts();
            cachedTextsLanguageTag = tag;
        }
        return cachedTexts;
    }

    // Every field of TextsDto in ui/src/bridge/types.ts, in declaration order.
    private static Dictionary<string, object> BuildTexts()
    {
        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["trayIcons"] = TrayText.TextFor(TextKey.TrayIcons),
            ["done"] = TrayText.TextFor(TextKey.Done),
            ["organize"] = TrayText.TextFor(TextKey.Organize),
            ["doneOrganizing"] = TrayText.TextFor(TextKey.DoneOrganizing),
            ["organizeIcons"] = TrayText.TextFor(TextKey.OrganizeIcons),
            ["organizeHint"] = TrayText.TextFor(TextKey.OrganizeHint),
            ["settings"] = TrayText.TextFor(TextKey.Settings),
            ["back"] = TrayText.TextFor(TextKey.Back),
            ["undo"] = TrayText.TextFor(TextKey.Undo),
            ["newGroupButton"] = TrayText.TextFor(TextKey.NewGroupButton),
            ["emptyBox"] = TrayText.TextFor(TextKey.EmptyBox),
            ["emptyBoxHint"] = TrayText.TextFor(TextKey.EmptyBoxHint),
            ["oneIcon"] = TrayText.TextFor(TextKey.OneIcon),
            ["iconCountTemplate"] = TrayText.TextFor(TextKey.IconCount),
            ["groupActionsTemplate"] = TrayText.TextFor(TextKey.GroupActions),
            ["groupMenuHint"] = TrayText.TextFor(TextKey.GroupMenuHint),
            ["moveGroupUp"] = TrayText.TextFor(TextKey.MoveGroupUp),
            ["moveGroupDown"] = TrayText.TextFor(TextKey.MoveGroupDown),
            ["rename"] = TrayText.TextFor(TextKey.Rename),
            ["dissolveGroup"] = TrayText.TextFor(TextKey.DissolveGroup),
            ["groupDropHint"] = TrayText.TextFor(TextKey.GroupDropHint),
            ["moveEarlier"] = TrayText.TextFor(TextKey.MoveEarlier),
            ["moveLater"] = TrayText.TextFor(TextKey.MoveLater),
            ["moveToGroup"] = TrayText.TextFor(TextKey.MoveToGroup),
            ["groupNameExample"] = TrayText.TextFor(TextKey.GroupNameExample),
            ["groupName"] = TrayText.TextFor(TextKey.GroupName),
            ["newGroup"] = TrayText.TextFor(TextKey.NewGroup),
            ["renameGroup"] = TrayText.TextFor(TextKey.RenameGroup),
            ["save"] = TrayText.TextFor(TextKey.Save),
            ["cancel"] = TrayText.TextFor(TextKey.Cancel),
            ["appearanceAndStartup"] = TrayText.TextFor(TextKey.AppearanceAndStartup),
            ["appearanceLinkHint"] = TrayText.TextFor(TextKey.AppearanceLinkHint),
            ["trayIconsLinkHint"] = TrayText.TextFor(TextKey.TrayIconsLinkHint),
            ["trayIconsHint"] = TrayText.TextFor(TextKey.TrayIconsHint),
            ["language"] = TrayText.TextFor(TextKey.Language),
            ["systemDefault"] = TrayText.TextFor(TextKey.SystemDefault),
            ["light"] = TrayText.TextFor(TextKey.Light),
            ["dark"] = TrayText.TextFor(TextKey.Dark),
            ["appearance"] = TrayText.TextFor(TextKey.Appearance),
            ["appearanceHint"] = TrayText.TextFor(TextKey.AppearanceHint),
            ["theme"] = TrayText.TextFor(TextKey.Theme),
            ["iconSize"] = TrayText.TextFor(TextKey.IconSize),
            ["iconSizeHint"] = TrayText.TextFor(TextKey.IconSizeHint),
            ["defaultSizeTemplate"] = TrayText.TextFor(TextKey.DefaultSize),
            ["showNames"] = TrayText.TextFor(TextKey.ShowNames),
            ["systemAcrylic"] = TrayText.TextFor(TextKey.SystemAcrylic),
            ["acrylicHint"] = TrayText.TextFor(TextKey.AcrylicHint),
            ["tint"] = TrayText.TextFor(TextKey.Tint),
            ["tintHint"] = TrayText.TextFor(TextKey.TintHint),
            ["startup"] = TrayText.TextFor(TextKey.Startup),
            ["startAtSignIn"] = TrayText.TextFor(TextKey.StartAtSignIn),
            ["startAtSignInHint"] = TrayText.TextFor(TextKey.StartAtSignInHint),
            ["searchIcons"] = TrayText.TextFor(TextKey.SearchIcons),
            ["refresh"] = TrayText.TextFor(TextKey.Refresh),
            ["collected"] = TrayText.TextFor(TextKey.Collected),
            ["rememberedOffline"] = TrayText.TextFor(TextKey.RememberedOffline),
            ["forgetAutoCollect"] = TrayText.TextFor(TextKey.ForgetAutoCollect),
            ["available"] = TrayText.TextFor(TextKey.Available),
            ["unavailable"] = TrayText.TextFor(TextKey.Unavailable),
            ["inspecting"] = TrayText.TextFor(TextKey.Inspecting),
            ["inspectFailed"] = TrayText.TextFor(TextKey.InspectFailed),
            ["noMatchingIcons"] = TrayText.TextFor(TextKey.NoMatchingIcons),
            ["explainIconTemplate"] = TrayText.TextFor(TextKey.ExplainIcon),
            ["trayTools"] = TrayText.TextFor(TextKey.TrayTools),
            ["openTrayBox"] = TrayText.TextFor(TextKey.OpenTrayBox),
            ["refreshTrayIcons"] = TrayText.TextFor(TextKey.RefreshTrayIcons),
            ["exitAndRestore"] = TrayText.TextFor(TextKey.ExitAndRestore),
            ["dropInGroupTemplate"] = TrayText.TextFor(TextKey.DropInGroup),
            ["releaseToCollect"] = TrayText.TextFor(TextKey.ReleaseToCollect),
            ["releaseToRestore"] = TrayText.TextFor(TextKey.ReleaseToRestore),
            ["releaseToCancel"] = TrayText.TextFor(TextKey.ReleaseToCancel),
            ["releaseToKeep"] = TrayText.TextFor(TextKey.ReleaseToKeep),
            ["releaseToMoveGroup"] = TrayText.TextFor(TextKey.ReleaseToMoveGroup),
            ["minimize"] = TrayText.TextFor(TextKey.MinimizeWindow),
            ["close"] = TrayText.TextFor(TextKey.CloseWindow)
        };
    }

    private Dictionary<string, object> BuildIconUpdates(UiSnapshotInput input)
    {
        var updates = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (TrayItem item in EnumerateItems(input))
        {
            if (item == null || String.IsNullOrEmpty(item.Key)) continue;
            if (item.Image == null) { iconVersions.Remove(item.Key); continue; }

            ulong fingerprint = item.ImageFingerprint != 0
                ? item.ImageFingerprint
                : (ulong)item.Image.Handle.ToInt64();

            (ulong Fingerprint, int Version) cached;
            bool cachedHit = iconVersions.TryGetValue(item.Key, out cached);
            if (cachedHit && cached.Fingerprint == fingerprint) continue;

            string url = TryEncodeIcon(item.Image);
            // A broken HICON must not take down the whole frame. Clear any
            // stale cache entry so a later handle/fingerprint can be retried.
            if (url == null) { iconVersions.Remove(item.Key); continue; }

            int version = cachedHit ? cached.Version + 1 : 1;
            iconVersions[item.Key] = (fingerprint, version);
            updates[item.Key] = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["v"] = version,
                ["url"] = url
            };
        }
        return updates;
    }

    private static IEnumerable<TrayItem> EnumerateItems(UiSnapshotInput input)
    {
        if (input.Groups != null)
        {
            foreach (BoxGroupInput group in input.Groups)
            {
                if (group == null || group.Items == null) continue;
                foreach (TrayItem item in group.Items) yield return item;
            }
        }
        if (input.IconsView == null) yield break;
        if (input.IconsView.Collected != null)
        {
            foreach (TrayItem item in input.IconsView.Collected) yield return item;
        }
        if (input.IconsView.Available != null)
        {
            foreach (TrayItem item in input.IconsView.Available) yield return item;
        }
    }

    private int IconVersionFor(TrayItem item)
    {
        if (item == null || String.IsNullOrEmpty(item.Key)) return 0;
        (ulong Fingerprint, int Version) cached;
        return iconVersions.TryGetValue(item.Key, out cached) ? cached.Version : 0;
    }

    private static string TryEncodeIcon(Icon icon)
    {
        try
        {
            using (Bitmap bitmap = icon.ToBitmap())
            using (MemoryStream stream = new MemoryStream())
            {
                bitmap.Save(stream, ImageFormat.Png);
                return "data:image/png;base64," + Convert.ToBase64String(stream.ToArray());
            }
        }
        catch (Exception)
        {
            return null;
        }
    }
}
