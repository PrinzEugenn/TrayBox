using System;
using static TrayText;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Streams;

namespace TrayBoxFluent;

public sealed partial class MainWindow
{
    private readonly UiSnapshotBuilder snapshotBuilder = new UiSnapshotBuilder();
    private readonly Dictionary<string, TaskCompletionSource<string>> pendingQueries =
        new Dictionary<string, TaskCompletionSource<string>>(StringComparer.Ordinal);
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer suspendTimer;

    private bool webInitStarted;
    private bool webReady;
    private TaskCompletionSource<bool> webReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    private string currentStatus = "";
    private bool organizing;
    private bool groupDragActive;
    private int? pendingGroupErrorRequestId;
    private string pendingGroupErrorMessage;
    private int? pendingGroupClosedRequestId;

    // Latest drop target reported from WebView2 during an active drag session.
    private string reportedDropGroupId;
    private string reportedDropBeforeKey;
    private bool reportedDropAcceptsBlank;
    private string reportedDropFeedback;

    private void InitializeWebUi()
    {
        UiWebView.DefaultBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
        _ = EnsureWebViewInitializedAsync();
    }

    private async Task EnsureWebViewInitializedAsync()
    {
        if (webInitStarted || disposed) return;
        webInitStarted = true;
        try
        {
            string profileDir = Path.GetDirectoryName(appearancePath);
            var env = await WebViewRuntime.GetEnvironmentAsync(profileDir);
            if (disposed) return;
            await UiWebView.EnsureCoreWebView2Async(env);
            if (disposed) return;
            var core = UiWebView.CoreWebView2;
            WebViewRuntime.ConfigureCore(core);
            core.WebMessageReceived += OnWebMessageReceived;
            core.ProcessFailed += delegate
            {
                if (disposed) return;
                webReady = false;
                webInitStarted = false;
                snapshotBuilder.ResetIconCache();
                webReadyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _ = EnsureWebViewInitializedAsync();
            };
            core.Navigate("https://" + WebViewRuntime.VirtualHost + "/index.html");
        }
        catch
        {
            webInitStarted = false;
        }
    }

    private async Task TrySuspendWebViewAsync()
    {
        try
        {
            var core = UiWebView.CoreWebView2;
            if (core != null && !showing && !disposed) await core.TrySuspendAsync();
        }
        catch { }
    }

    private void SetStatus(string text)
    {
        currentStatus = text ?? "";
        PushUiState();
    }

    private void PushUiState()
    {
        if (disposed || !webReady) return;
        var core = UiWebView.CoreWebView2;
        if (core == null) return;

        var input = BuildCurrentSnapshotInput();
        string json = snapshotBuilder.BuildMainStateJson(input);
        pendingGroupErrorRequestId = null;
        pendingGroupErrorMessage = null;
        pendingGroupClosedRequestId = null;
        core.PostWebMessageAsJson(json);
    }

    private UiSnapshotInput BuildCurrentSnapshotInput()
    {
        var items = BoxItems();
        string saveError = null;
        if (view == PanelView.Box)
        {
            try { layout.Remember(items.Keys); }
            catch (IOException) { saveError = TextFor(TextKey.GroupOrderSaveFailed); }
            catch (UnauthorizedAccessException) { saveError = TextFor(TextKey.GroupOrderAccessDenied); }
        }

        var groups = new List<BoxGroupInput>();
        int groupIndex = -1;
        foreach (var group in layout.Groups)
        {
            groupIndex++;
            var ordered = layout.Order(items.Keys, group.Id);
            if (ordered.Count == 0 && !organizing && group.Id == BoxLayout.DefaultGroup && items.Count == 0)
                continue;
            var groupInput = new BoxGroupInput
            {
                Id = group.Id,
                Name = group.Id == BoxLayout.DefaultGroup && !organizing ? TextFor(TextKey.Collected) : group.Name,
                RawName = group.Name,
                IsDefault = group.Id == BoxLayout.DefaultGroup,
                Index = groupIndex,
                CanMoveUp = layout.CanMoveGroup(group.Id, -1),
                CanMoveDown = layout.CanMoveGroup(group.Id, 1)
            };
            foreach (var key in ordered)
            {
                if (items.TryGetValue(key, out var item))
                    groupInput.AddItem(item, key);
            }
            groups.Add(groupInput);
        }

        string status = saveError ?? currentStatus;
        if (view == PanelView.Box)
        {
            string defaultHint = engine.SelectionPersistencePending ? TextFor(TextKey.PendingSave)
                : organizing ? TextFor(TextKey.OrganizingHint)
                : groups.Exists(g => !g.IsDefault) ? TextFor(TextKey.GroupDragHint)
                : items.Count == 0 ? TextFor(TextKey.DragIntoBox) : TextFor(TextKey.DragOutOfBox);
            if (String.IsNullOrEmpty(status)) status = ComputeUndoStatus(defaultHint);
        }
        else if (view == PanelView.Icons)
        {
            string iconDefault = engine.SelectionPersistencePending ? TextFor(TextKey.PendingSave) : "";
            if (String.IsNullOrEmpty(status)) status = ComputeUndoStatus(iconDefault);
        }

        IconsViewInput iconsView = null;
        if (view == PanelView.Icons)
        {
            iconsView = BuildIconsViewInput();
        }

        bool isPublic = false;
        isPublic = true;

        bool startupEnabled;
        if (view == PanelView.Appearance || !cachedStartupEnabled.HasValue)
        {
            startupEnabled = Startup.Enabled;
            cachedStartupEnabled = startupEnabled;
        }
        else
        {
            startupEnabled = cachedStartupEnabled.Value;
        }

        return new UiSnapshotInput
        {
            View = view.ToString(),
            Organizing = organizing,
            IsPublicBuild = isPublic,
            TotalBoxedCount = items.Count,
            Groups = groups,
            Status = status ?? "",
            CanUndo = CanShowUndo(),
            Appearance = appearance,
            ResolvedDark = Root.ActualTheme == Microsoft.UI.Xaml.ElementTheme.Dark,
            StartupEnabled = startupEnabled,
            HighContrast = accessibility.HighContrast,
            AnimationsEnabled = systemUi.AnimationsEnabled,
            IconsView = iconsView,
            GroupEditorErrorRequestId = pendingGroupErrorRequestId,
            GroupEditorErrorMessage = pendingGroupErrorMessage,
            GroupEditorClosedRequestId = pendingGroupClosedRequestId
        };
    }

    private IconsViewInput BuildIconsViewInput()
    {
        var result = new IconsViewInput
        {
            Inspecting = visibleTrayIcons == null,
            InspectFailed = inspectionFailed
        };

        var captured = engine.Snapshot();
        captured.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Tip, b.Tip));
        int diagIdx = 0;

        foreach (var item in captured)
        {
            if (TrayEngine.IsOwnIcon(item)) continue;
            string label = item.Label(TextFor(TextKey.AppIcon));
            var issue = item.Boxed ? null : TrayEngine.BoxingIssue(item);
            if (issue != null)
            {
                result.Unavailable.Add(("partial:" + item.Key + ":" + (diagIdx++), label, issue, TextFor(TextKey.PartialRegistration)));
            }
            else if (item.Boxed)
            {
                result.Collected.Add(item);
            }
            else
            {
                result.Available.Add(item);
            }
        }

        foreach (string key in engine.MissingSelections())
        {
            bool decoded = TrayEngine.DescribeSelection(key, out string path, out string id);
            string label = decoded ? Path.GetFileName(path) + " · " + id : key;
            result.Offline.Add((key, label, path ?? ""));
        }

        if (visibleTrayIcons != null)
        {
            foreach (var icon in visibleTrayIcons)
            {
                if (VisibleTrayInspector.IsKnown(icon, captured, sourceBounds) ||
                    VisibleTrayInspector.IsVisibleCollected(icon, captured, engine.IsCapturing))
                    continue;
                if (!discoveryNotes.TryGetValue(icon.Name, out var note))
                    note = TextFor(TextKey.RegistrationMissing);
                string cleanName = icon.Name.Replace('\n', ' ');
                result.Unavailable.Add(("visible:" + cleanName + ":" + (diagIdx++), cleanName, note, TextFor(TextKey.RegistrationNeeded)));
            }
        }

        return result;
    }

    private void PushDragFrame(bool active, string mode, double clientX, double clientY, bool inside)
    {
        if (disposed || !webReady) return;
        var core = UiWebView.CoreWebView2;
        if (core == null) return;
        core.PostWebMessageAsJson(UiSnapshotBuilder.BuildDragFrameJson(active, mode, clientX, clientY, inside, organizing));
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (disposed) return;
        try
        {
            using var doc = JsonDocument.Parse(args.WebMessageAsJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("type", out var typeProp)) return;
            string type = typeProp.GetString();

            switch (type)
            {
                case "ready":
                    webReady = true;
                    snapshotBuilder.ResetIconCache();
                    webReadyTcs.TrySetResult(true);
                    PushUiState();
                    break;

                case "navigate":
                    {
                        string v = root.GetProperty("view").GetString();
                        if (v == "Manage") ManageClicked(this, null);
                        else if (v == "Appearance") RenderAppearance();
                        else if (v == "Icons") OpenIconSettings();
                        else if (v == "Box") { navigating = false; managing = false; Render(); }
                        break;
                    }

                case "navigateBack":
                    NavigateBack();
                    break;

                case "toggleOrganize":
                    organizing = !organizing;
                    lastClickItem = null;
                    currentStatus = "";
                    Render();
                    break;

                case "undo":
                    PerformUndo();
                    break;

                case "escapePressed":
                    HandleEscape();
                    break;

                case "windowDragStart":
                    {
                        int seq = root.TryGetProperty("seq", out var sp) && sp.ValueKind == JsonValueKind.Number ? sp.GetInt32() : 0;
                        BeginWindowDrag(seq);
                        break;
                    }

                case "windowDragEnd":
                    {
                        int seq = root.TryGetProperty("seq", out var sp) && sp.ValueKind == JsonValueKind.Number ? sp.GetInt32() : 0;
                        EndWindowDrag(seq, false);
                        break;
                    }

                case "windowMinimize":
                    MinimizeWindow();
                    break;

                case "windowClose":
                    CloseWindowToTray();
                    break;

                case "tilePointerDown":
                    {
                        string itemKey = root.GetProperty("itemKey").GetString();
                        bool right = root.GetProperty("right").GetBoolean();
                        var item = FindItemByKey(itemKey);
                        if (item == null || (organizing && right)) break;
                        itemPressed = true;
                        pressedItem = item;
                        pressedRight = right;
                        itemDragging = false;
                        itemReleasePoint = null;
                        itemPressPoint = System.Windows.Forms.Cursor.Position;
                        if (GetWindowRect(hwnd, out var r))
                            item.Anchor = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                        if (right) engine.Send(item, 0x204u, itemPressPoint);
                        else StartDragFrames(item);
                        break;
                    }

                case "tilePointerUp":
                    {
                        if (!itemPressed) break;
                        double cx = root.GetProperty("clientX").GetDouble();
                        double cy = root.GetProperty("clientY").GetDouble();
                        itemReleasePoint = WebDipToScreen(cx, cy);
                        CompleteClick();
                        break;
                    }

                case "tileKeyActivate":
                    {
                        if (organizing) break;
                        string itemKey = root.GetProperty("itemKey").GetString();
                        var item = FindItemByKey(itemKey);
                        if (item == null) break;
                        double cx = root.GetProperty("centerX").GetDouble();
                        double cy = root.GetProperty("centerY").GetDouble();
                        var center = WebDipToScreen(cx, cy);
                        if (!engine.Send(item, 0x201u, center) || !engine.Send(item, 0x202u, center) ||
                            (item.Version >= 3 && !engine.Send(item, 0x400u, center)))
                            SetStatus(engine.LastOperationError);
                        break;
                    }

                case "tileMove":
                    {
                        string itemKey = root.GetProperty("itemKey").GetString();
                        string groupId = root.GetProperty("groupId").GetString();
                        string beforeKey = root.TryGetProperty("beforeKey", out var bk) && bk.ValueKind == JsonValueKind.String
                            ? bk.GetString()
                            : null;
                        var item = FindItemByKey(itemKey);
                        if (item != null) ChangeIcon(item, true, groupId, beforeKey);
                        break;
                    }

                case "groupCreate":
                    {
                        int reqId = root.GetProperty("requestId").GetInt32();
                        string name = root.GetProperty("name").GetString();
                        HandleGroupSave(reqId, null, name);
                        break;
                    }

                case "groupRename":
                    {
                        int reqId = root.GetProperty("requestId").GetInt32();
                        string groupId = root.GetProperty("groupId").GetString();
                        string name = root.GetProperty("name").GetString();
                        HandleGroupSave(reqId, groupId, name);
                        break;
                    }

                case "groupMove":
                    {
                        string groupId = root.GetProperty("groupId").GetString();
                        int dest = root.GetProperty("destination").GetInt32();
                        string name = null;
                        foreach (var g in layout.Groups) if (g.Id == groupId) { name = g.Name; break; }
                        if (name != null) ChangeGroupOrder(groupId, name, dest);
                        break;
                    }

                case "groupDissolve":
                    {
                        string groupId = root.GetProperty("groupId").GetString();
                        BoxGroup found = null;
                        foreach (var g in layout.Groups) if (g.Id == groupId) { found = g; break; }
                        if (found != null) DissolveGroup(found);
                        break;
                    }

                case "groupDragState":
                    {
                        bool active = root.GetProperty("active").GetBoolean();
                        groupDragActive = active;
                        if (!active) QueueEngineRefresh();
                        break;
                    }

                case "dragSlotReport":
                    {
                        reportedDropGroupId = root.TryGetProperty("groupId", out var gp) && gp.ValueKind == JsonValueKind.String ? gp.GetString() : null;
                        reportedDropBeforeKey = root.TryGetProperty("beforeKey", out var bp) && bp.ValueKind == JsonValueKind.String ? bp.GetString() : null;
                        reportedDropAcceptsBlank = root.TryGetProperty("acceptsBlank", out var ab) && ab.GetBoolean();
                        reportedDropFeedback = root.TryGetProperty("feedback", out var fb) && fb.ValueKind == JsonValueKind.String ? fb.GetString() : "";
                        if ((tracking || itemDragging) && !String.IsNullOrEmpty(reportedDropFeedback) && currentStatus != reportedDropFeedback)
                        {
                            currentStatus = reportedDropFeedback;
                            PushUiState();
                        }
                        break;
                    }

                case "setTheme":
                    {
                        string t = root.GetProperty("theme").GetString();
                        appearance.Theme = t == "light" || t == "dark" ? t : "system";
                        SaveAppearance();
                        break;
                    }

                case "setLanguage":
                    {
                        string lang = root.GetProperty("language").GetString();
                        if (lang != "system" && lang != "zh-Hans" && lang != "en") lang = "system";
                        if (lang != appearance.Language)
                        {
                            appearance.Language = lang;
                            TrayText.Use(lang);
                            inspectionGeneration++;
                            boundsGeneration++;
                            diagnosticRevision++;
                            discoveryNotes.Clear();
                            targetedNameRetry.Clear();
                            WindowSurface.Language = TrayText.LanguageTag;
                            SaveAppearance();
                        }
                        break;
                    }

                case "setBoxIconSize":
                    {
                        int sz = root.GetProperty("size").GetInt32();
                        if (Array.IndexOf(AppearanceSettings.BoxIconSizes, sz) >= 0)
                        {
                            appearance.BoxIconSize = sz;
                            SaveAppearance();
                        }
                        break;
                    }

                case "setShowBoxIconNames":
                    appearance.ShowBoxIconNames = root.GetProperty("value").GetBoolean();
                    SaveAppearance();
                    break;

                case "setAcrylic":
                    appearance.Acrylic = root.GetProperty("value").GetBoolean();
                    SaveAppearance();
                    break;

                case "setOpacity":
                    appearance.Opacity = Math.Clamp(root.GetProperty("value").GetInt32(), 80, 100);
                    SaveAppearanceDebounced();
                    break;

                case "setStartup":
                    {
                        bool enable = root.GetProperty("value").GetBoolean();
                        try { Startup.Enabled = enable; cachedStartupEnabled = enable; PushUiState(); }
                        catch { SetStatus(TextFor(TextKey.StartupChangeFailed)); }
                        break;
                    }

                case "setIconBoxed":
                    {
                        string itemKey = root.GetProperty("itemKey").GetString();
                        bool boxed = root.GetProperty("boxed").GetBoolean();
                        var item = FindItemByKey(itemKey);
                        if (item != null && item.Boxed != boxed) ChangeIcon(item, boxed);
                        else PushUiState();
                        break;
                    }

                case "forgetOffline":
                    {
                        string key = root.GetProperty("key").GetString();
                        bool removed = engine.ForgetMissingSelection(key);
                        if (removed)
                        {
                            try { layout.Forget(key); }
                            catch (IOException) { }
                            catch (UnauthorizedAccessException) { }
                            lastChange = null;
                            undoCompleted = false;
                        }
                        RenderIconSettings();
                        if (!removed) SetStatus(TextFor(TextKey.SelectionNowOnline));
                        break;
                    }

                case "refreshIcons":
                    RefreshTrayIcons();
                    break;

                case "testMenuAction":
                    {
                        break;
                    }

                case "testQueryResult":
                    {
                        string id = root.GetProperty("id").GetString();
                        string val = root.GetProperty("value").GetString();
                        if (pendingQueries.TryGetValue(id, out var tcs))
                        {
                            pendingQueries.Remove(id);
                            tcs.TrySetResult(val ?? "");
                        }
                        break;
                    }
            }
        }
        catch { }
    }

    private void HandleGroupSave(int requestId, string groupId, string name)
    {
        try
        {
            if (String.IsNullOrEmpty(groupId)) layout.AddGroup(name);
            else layout.RenameGroup(groupId, name);
            if (lastChange?.RemovedGroup != null) lastChange = null;
            pendingGroupClosedRequestId = requestId;
            pendingGroupErrorRequestId = null;
            pendingGroupErrorMessage = null;
            currentStatus = "";
            Render();
        }
        catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
        {
            pendingGroupErrorRequestId = requestId;
            pendingGroupErrorMessage = ex is ArgumentException ? ex.Message : TextFor(TextKey.GroupSaveFailed);
            PushUiState();
        }
    }

    private void DissolveGroup(BoxGroup group)
    {
        try
        {
            var removed = layout.RemoveGroup(group.Id);
            if (removed == null) return;
            lastChange = new UndoEntry
            {
                RemovedGroup = removed,
                GroupLabel = group.Name,
                Message = TextKey.GroupDissolved
            };
            undoCompleted = false;
            currentStatus = "";
            Render();
        }
        catch (IOException) { SetStatus(TextFor(TextKey.LayoutSaveFailed)); }
        catch (UnauthorizedAccessException) { SetStatus(TextFor(TextKey.LayoutAccessDenied)); }
    }

    private TrayItem FindItemByKey(string itemKey)
    {
        if (String.IsNullOrEmpty(itemKey)) return null;
        foreach (var item in engine.Snapshot())
            if (item.Key == itemKey) return item;
        return null;
    }

    private Point WebDipToScreen(double dipX, double dipY)
    {
        double scale = Root.XamlRoot?.RasterizationScale ?? (GetDpiForWindow(hwnd) / 96.0);
        double captionH = CaptionRegion.Visibility == Microsoft.UI.Xaml.Visibility.Visible ? CaptionRegion.ActualHeight : 0;
        var pt = new Point((int)Math.Round(dipX * scale), (int)Math.Round((dipY + captionH) * scale));
        ClientToScreen(hwnd, ref pt);
        return pt;
    }

    private bool ScreenToWebDip(Point screen, out double dipX, out double dipY)
    {
        dipX = dipY = 0;
        if (!ScreenToClient(hwnd, ref screen)) return false;
        double scale = Root.XamlRoot?.RasterizationScale ?? (GetDpiForWindow(hwnd) / 96.0);
        if (scale <= 0) scale = 1;
        double captionH = CaptionRegion.Visibility == Microsoft.UI.Xaml.Visibility.Visible ? CaptionRegion.ActualHeight : 0;
        dipX = screen.X / scale;
        dipY = screen.Y / scale - captionH;
        return true;
    }

    private async Task<string> QueryWebUiAsync(string query, string arg, int timeoutMs = 3000)
    {
        if (!webReady || UiWebView.CoreWebView2 == null) return "";
        string id = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        pendingQueries[id] = tcs;
        UiWebView.CoreWebView2.PostWebMessageAsJson(UiSnapshotBuilder.BuildTestQueryJson(id, query, arg));
        var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
        pendingQueries.Remove(id);
        return completed == tcs.Task ? tcs.Task.Result : "";
    }

}
