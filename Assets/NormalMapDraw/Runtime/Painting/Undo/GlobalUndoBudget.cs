using System;
using System.Collections.Generic;

namespace NormalMapDraw.Painting
{
    public sealed class GlobalUndoBudget
    {
        public const long DefaultCapacityBytes = 512L * 1024L * 1024L;
        public const int DefaultStepLimit = 50;

        private readonly LinkedList<UndoEntry> _oldestFirst = new();
        private readonly Dictionary<int, LinkedList<UndoEntry>> _byMaterial = new();

        public GlobalUndoBudget(long capacityBytes = DefaultCapacityBytes, int stepLimit = DefaultStepLimit)
        {
            if (capacityBytes <= 0) throw new ArgumentOutOfRangeException(nameof(capacityBytes));
            if (stepLimit <= 0) throw new ArgumentOutOfRangeException(nameof(stepLimit));
            CapacityBytes = capacityBytes;
            StepLimit = stepLimit;
        }

        public long CapacityBytes { get; }
        public int StepLimit { get; }
        public long UsedBytes { get; private set; }
        public int Count => _oldestFirst.Count;

        public void Push(int materialIndex, string layerId, long byteCount, Action restore, Action release = null)
        {
            if (materialIndex < 0) throw new ArgumentOutOfRangeException(nameof(materialIndex));
            if (string.IsNullOrEmpty(layerId)) throw new ArgumentException("Layer ID is required.", nameof(layerId));
            if (byteCount < 0 || byteCount > CapacityBytes) throw new ArgumentOutOfRangeException(nameof(byteCount));
            if (restore == null) throw new ArgumentNullException(nameof(restore));

            var entry = new UndoEntry(materialIndex, layerId, byteCount, restore, release);
            LinkedListNode<UndoEntry> globalNode = _oldestFirst.AddLast(entry);
            entry.GlobalNode = globalNode;
            if (!_byMaterial.TryGetValue(materialIndex, out LinkedList<UndoEntry> materialEntries))
            {
                materialEntries = new LinkedList<UndoEntry>();
                _byMaterial.Add(materialIndex, materialEntries);
            }

            entry.MaterialNode = materialEntries.AddLast(entry);
            UsedBytes += byteCount;
            Trim();
        }

        public bool Undo(int materialIndex)
        {
            if (!_byMaterial.TryGetValue(materialIndex, out LinkedList<UndoEntry> entries) || entries.Last == null)
            {
                return false;
            }

            UndoEntry entry = entries.Last.Value;
            Remove(entry, release: false);
            entry.Restore();
            entry.Release?.Invoke();
            return true;
        }

        public void Clear()
        {
            while (_oldestFirst.First != null)
            {
                Remove(_oldestFirst.First.Value, release: true);
            }
        }

        private void Trim()
        {
            while (_oldestFirst.Count > StepLimit || UsedBytes > CapacityBytes)
            {
                Remove(_oldestFirst.First.Value, release: true);
            }
        }

        private void Remove(UndoEntry entry, bool release)
        {
            _oldestFirst.Remove(entry.GlobalNode);
            if (_byMaterial.TryGetValue(entry.MaterialIndex, out LinkedList<UndoEntry> materialEntries))
            {
                materialEntries.Remove(entry.MaterialNode);
                if (materialEntries.Count == 0) _byMaterial.Remove(entry.MaterialIndex);
            }

            UsedBytes -= entry.ByteCount;
            if (release) entry.Release?.Invoke();
        }

        private sealed class UndoEntry
        {
            public UndoEntry(int materialIndex, string layerId, long byteCount, Action restore, Action release)
            {
                MaterialIndex = materialIndex;
                LayerId = layerId;
                ByteCount = byteCount;
                Restore = restore;
                Release = release;
            }

            public int MaterialIndex { get; }
            public string LayerId { get; }
            public long ByteCount { get; }
            public Action Restore { get; }
            public Action Release { get; }
            public LinkedListNode<UndoEntry> GlobalNode { get; set; }
            public LinkedListNode<UndoEntry> MaterialNode { get; set; }
        }
    }
}
