using CetakFotoStudio.Models;

namespace CetakFotoStudio.Services;

public sealed class DocumentSnapshot
{
    public required string Description { get; init; }
    public required List<CanvasPage> Pages { get; init; }
    public required int ActivePageIndex { get; init; }
    public string? SelectedItemId { get; init; }
    public string? MergeKey { get; init; }
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
}

public sealed class UndoRedoService
{
    private readonly Stack<DocumentSnapshot> _undoStack = new();
    private readonly Stack<DocumentSnapshot> _redoStack = new();
    private readonly int _maxSteps;

    public UndoRedoService(int maxSteps = 50)
    {
        _maxSteps = Math.Max(10, maxSteps);
    }

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public string NextUndoDescription => _undoStack.Count > 0 ? _undoStack.Peek().Description : string.Empty;
    public string NextRedoDescription => _redoStack.Count > 0 ? _redoStack.Peek().Description : string.Empty;

    public event EventHandler? StateChanged;

    public static DocumentSnapshot Capture(
        IEnumerable<CanvasPage> pages,
        int activePageIndex,
        string? selectedItemId,
        string description,
        string? mergeKey = null)
    {
        return new DocumentSnapshot
        {
            Description = description,
            Pages = pages.Select(p => p.Clone()).ToList(),
            ActivePageIndex = Math.Max(0, activePageIndex),
            SelectedItemId = selectedItemId,
            MergeKey = mergeKey,
            TimestampUtc = DateTime.UtcNow
        };
    }

    public void Record(DocumentSnapshot beforeState)
    {
        // Coalesce rapid consecutive edits (e.g., slider drag or typing) into one clean Undo step
        if (!string.IsNullOrEmpty(beforeState.MergeKey) && _undoStack.Count > 0)
        {
            var top = _undoStack.Peek();
            if (top.MergeKey == beforeState.MergeKey &&
                (beforeState.TimestampUtc - top.TimestampUtc).TotalMilliseconds < 650)
            {
                _redoStack.Clear();
                StateChanged?.Invoke(this, EventArgs.Empty);
                return;
            }
        }

        _undoStack.Push(beforeState);
        TrimUndoStack();
        _redoStack.Clear();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public DocumentSnapshot? Undo(DocumentSnapshot currentState)
    {
        if (_undoStack.Count == 0) return null;
        var prev = _undoStack.Pop();
        _redoStack.Push(new DocumentSnapshot
        {
            Description = prev.Description,
            Pages = currentState.Pages,
            ActivePageIndex = currentState.ActivePageIndex,
            SelectedItemId = currentState.SelectedItemId
        });
        StateChanged?.Invoke(this, EventArgs.Empty);
        return prev;
    }

    public DocumentSnapshot? Redo(DocumentSnapshot currentState)
    {
        if (_redoStack.Count == 0) return null;
        var next = _redoStack.Pop();
        _undoStack.Push(new DocumentSnapshot
        {
            Description = next.Description,
            Pages = currentState.Pages,
            ActivePageIndex = currentState.ActivePageIndex,
            SelectedItemId = currentState.SelectedItemId
        });
        StateChanged?.Invoke(this, EventArgs.Empty);
        return next;
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TrimUndoStack()
    {
        if (_undoStack.Count <= _maxSteps) return;
        var keep = _undoStack.Take(_maxSteps).Reverse().ToList();
        _undoStack.Clear();
        foreach (var item in keep)
            _undoStack.Push(item);
    }
}
