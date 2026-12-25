using System.Collections.Generic;

namespace MapEditor.Format.Editing
{
    /// <summary>Undo and redo history. Holds at most <c>capacity</c> commands, dropping the oldest.</summary>
    public sealed class UndoStack
    {
        public const int DefaultCapacity = 500;

        private readonly int _capacity;
        private readonly List<IEditCommand> _undo = new List<IEditCommand>(); // newest last
        private readonly Stack<IEditCommand> _redo = new Stack<IEditCommand>();

        public UndoStack(int capacity = DefaultCapacity) => _capacity = capacity;

        public int UndoCount => _undo.Count;
        public int RedoCount => _redo.Count;

        /// <summary>Records an executed command and discards the redo history.</summary>
        public void Push(IEditCommand c)
        {
            _redo.Clear();
            Add(c);
        }

        /// <summary>The command to undo (now redoable), or null.</summary>
        public IEditCommand Undo()
        {
            if (_undo.Count == 0) return null;
            var c = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            _redo.Push(c);
            return c;
        }

        /// <summary>The command to redo (now undoable), or null.</summary>
        public IEditCommand Redo()
        {
            if (_redo.Count == 0) return null;
            var c = _redo.Pop();
            Add(c);
            return c;
        }

        private void Add(IEditCommand c)
        {
            _undo.Add(c);
            if (_undo.Count > _capacity) _undo.RemoveAt(0);
        }
    }
}
