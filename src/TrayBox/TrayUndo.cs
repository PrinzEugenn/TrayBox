using System;
using static TrayText;
using System.IO;

namespace TrayBoxFluent;

public sealed partial class MainWindow
{
    private sealed class UndoEntry
    {
        internal TrayItem Item;
        internal string Key;
        internal TextKey Message;
        internal BoxPosition Position;
        internal bool WasBoxed, ChangedVisibility;
        internal string GroupId, GroupLabel;
        internal int OriginalGroupIndex;
        internal RemovedGroup RemovedGroup;
    }

    private UndoEntry lastChange;
    private bool undoCompleted;

    private void ChangeGroupOrder(string id, string name, int destination)
    {
        if (!SaveGroupOrder(id, name, destination)) return;
        Render();
    }

    private bool SaveGroupOrder(string id, string name, int destination)
    {
        try
        {
            int original = layout.GroupIndex(id);
            if (!layout.MoveGroupTo(id, destination)) return false;
            lastChange = new UndoEntry
            {
                GroupId = id,
                GroupLabel = name,
                OriginalGroupIndex = original,
                Message = TextKey.GroupMoved
            };
            undoCompleted = false;
            return true;
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            SetStatus(TextFor(TextKey.PersistGroupOrderFailed));
            return false;
        }
    }

    private bool ChangeIcon(TrayItem item, bool boxed, string group = null, string beforeKey = null)
    {
        if (!engine.ContainsItem(item))
        {
            SetStatus(TextFor(TextKey.IdentityChanged));
            return false;
        }
        var key = engine.SelectionKey(item) ?? item.Key;
        var original = layout.PositionOf(key);
        bool wasBoxed = item.Boxed;
        bool visibilityChanged = wasBoxed != boxed;
        if (visibilityChanged && !engine.SetBoxed(item, boxed))
        {
            SetStatus(engine.LastOperationError);
            return false;
        }

        string layoutError = null;
        if (group != null && (group != original.Group || beforeKey != original.BeforeKey))
        {
            try { layout.Move(key, group, beforeKey); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                layoutError = TextFor(TextKey.PersistPositionFailed);
            }
        }
        var current = layout.PositionOf(key);
        if (visibilityChanged || original.Group != current.Group || original.BeforeKey != current.BeforeKey)
        {
            undoCompleted = false;
            lastChange = new UndoEntry
            {
                Item = item,
                Key = key,
                Position = original,
                WasBoxed = wasBoxed,
                ChangedVisibility = visibilityChanged,
                Message = visibilityChanged ? (boxed ? TextKey.Collected : TextKey.Restored) : TextKey.Moved
            };
        }
        RenderAfterIconChange();
        if (layoutError != null) SetStatus(layoutError);
        return true;
    }

    private void RenderAfterIconChange()
    {
        if (managing) RenderIconSettings();
        else Render();
    }

    private string ComputeUndoStatus(string fallbackStatus)
    {
        if (lastChange != null && !engine.SelectionPersistencePending)
        {
            var name = lastChange.GroupLabel ?? lastChange.Item?.Label(TextFor(TextKey.Icon));
            var label = String.IsNullOrWhiteSpace(name) ? TextFor(TextKey.Icon) : name.Replace('\n', ' ').Replace('\r', ' ');
            return TextFor(lastChange.Message) + " · " + label;
        }
        return undoCompleted && !engine.SelectionPersistencePending ? TextFor(TextKey.Undone) : fallbackStatus;
    }

    private bool CanShowUndo()
    {
        return lastChange != null && (view == PanelView.Box || view == PanelView.Icons);
    }

    private void PerformUndo()
    {
        var change = lastChange;
        if (change == null || tracking || itemPressed || groupDragActive) return;
        if (change.Item != null && !engine.ContainsItem(change.Item))
        {
            lastChange = null;
            RenderAfterIconChange();
            SetStatus(TextFor(TextKey.UndoIconChanged));
            return;
        }
        if (change.ChangedVisibility)
        {
            if (change.Item.Boxed != change.WasBoxed && !engine.SetBoxed(change.Item, change.WasBoxed))
            {
                SetStatus(engine.LastOperationError);
                return;
            }
        }
        try
        {
            if (change.RemovedGroup != null) layout.RestoreGroup(change.RemovedGroup);
            else if (change.GroupId == null) layout.RestorePosition(change.Key, change.Position);
            else if (!layout.MoveGroupTo(change.GroupId, change.OriginalGroupIndex))
            {
                lastChange = null;
                RenderAfterIconChange();
                SetStatus(TextFor(TextKey.UndoGroupChanged));
                return;
            }
        }
        catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
        {
            SetStatus(TextFor(TextKey.UndoPositionFailed));
            return;
        }
        lastChange = null;
        undoCompleted = true;
        RenderAfterIconChange();
        SetStatus(engine.SelectionPersistencePending ? TextFor(TextKey.UndoSavePending) : TextFor(TextKey.Undone));
    }
}
