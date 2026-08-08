using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NormalMapDraw.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace NormalMapDraw.Painting
{
    /// <summary>
    /// Keeps only the active material's signed R16F layers on the GPU. Inactive
    /// layers are stored as independently compressed, atomically replaced cache files.
    /// </summary>
    public sealed class CompressedR16fWorkspaceResidency : IMaterialWorkspaceResidency, IDisposable
    {
        private const uint CacheMagic = 0x31444D4E; // NMD1
        private readonly string _cacheRoot;
        private readonly Dictionary<string, RenderTexture> _activeLayers = new(StringComparer.Ordinal);
        private string _activeWorkspaceId = string.Empty;
        private bool _disposed;

        public CompressedR16fWorkspaceResidency(string cacheRoot = null)
        {
            _cacheRoot = string.IsNullOrWhiteSpace(cacheRoot)
                ? Path.Combine(Application.temporaryCachePath, "NormalMapDraw", "material-cache")
                : Path.GetFullPath(cacheRoot);
            Directory.CreateDirectory(_cacheRoot);
        }

        public IReadOnlyDictionary<string, RenderTexture> ActiveLayers => _activeLayers;

        public void MarkDirty(string layerId)
        {
            ThrowIfDisposed();
            if (!_activeLayers.ContainsKey(layerId))
            {
                throw new KeyNotFoundException($"Layer '{layerId}' is not resident.");
            }

            DirtyLayerIds.Add(layerId);
        }

        public HashSet<string> DirtyLayerIds { get; } = new(StringComparer.Ordinal);

        public RenderTexture AddResidentLayer(MaterialWorkspaceRecord workspace, HeightLayerRecord layer)
        {
            ThrowIfDisposed();
            ValidateActive(workspace);
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            if (_activeLayers.ContainsKey(layer.layerId)) throw new InvalidOperationException("Height layer is already resident.");
            RenderTexture target = CreateLayerTexture(workspace.canvasWidth, workspace.canvasHeight, layer.name);
            Clear(target);
            _activeLayers.Add(layer.layerId, target);
            DirtyLayerIds.Add(layer.layerId);
            return target;
        }

        public async Task SaveDirtyTilesAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            ValidateActive(workspace);
            if (DirtyLayerIds.Count == 0) return;

            var pending = new List<(string LayerId, string Path, byte[] Raw)>();
            foreach (HeightLayerRecord layer in workspace.layers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (layer == null || !DirtyLayerIds.Contains(layer.layerId)) continue;
                if (!_activeLayers.TryGetValue(layer.layerId, out RenderTexture texture)) continue;
                byte[] raw = await ReadR16fAsync(texture, cancellationToken);
                string path = GetLayerPath(workspace, layer, assignEntry: true);
                pending.Add((layer.layerId, path, raw));
            }

            await Task.Run(() =>
            {
                foreach (var item in pending)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    WriteAtomic(item.Path, Encode(workspace.canvasWidth, workspace.canvasHeight, item.Raw));
                }
            }, cancellationToken);

            foreach (var item in pending) DirtyLayerIds.Remove(item.LayerId);
        }

        public async Task LoadAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (_activeLayers.Count != 0)
            {
                throw new InvalidOperationException("Unload the current workspace before loading another.");
            }

            var loadedBytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            await Task.Run(() =>
            {
                foreach (HeightLayerRecord layer in workspace.layers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string path = GetLayerPath(workspace, layer, assignEntry: false);
                    if (!File.Exists(path)) continue;
                    loadedBytes.Add(layer.layerId, Decode(path, workspace.canvasWidth, workspace.canvasHeight));
                }
            }, cancellationToken);

            try
            {
                foreach (HeightLayerRecord layer in workspace.layers)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    RenderTexture target = CreateLayerTexture(workspace.canvasWidth, workspace.canvasHeight, layer.name);
                    _activeLayers.Add(layer.layerId, target);
                    if (loadedBytes.TryGetValue(layer.layerId, out byte[] raw)) UploadR16f(target, raw);
                    else Clear(target);
                }

                _activeWorkspaceId = workspace.workspaceId;
                DirtyLayerIds.Clear();
            }
            catch
            {
                ReleaseAll();
                throw;
            }
        }

        public Task UnloadAsync(MaterialWorkspaceRecord workspace, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            ValidateActive(workspace);
            ReleaseAll();
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseAll();
        }

        private static Task<byte[]> ReadR16fAsync(RenderTexture texture, CancellationToken cancellationToken)
        {
            var completion = new TaskCompletionSource<byte[]>();
            CancellationTokenRegistration registration = cancellationToken.Register(
                () => completion.TrySetCanceled(cancellationToken));
            AsyncGPUReadback.Request(texture, 0, request =>
            {
                registration.Dispose();
                if (request.hasError)
                {
                    completion.TrySetException(new IOException("GPU readback failed for an R16F height layer."));
                    return;
                }

                var words = request.GetData<ushort>();
                var raw = new byte[words.Length * sizeof(ushort)];
                for (int index = 0; index < words.Length; index++)
                {
                    ushort word = words[index];
                    raw[index * 2] = (byte)word;
                    raw[index * 2 + 1] = (byte)(word >> 8);
                }

                completion.TrySetResult(raw);
            });
            return completion.Task;
        }

        private static byte[] Encode(int width, int height, byte[] raw)
        {
            using var output = new MemoryStream();
            using (var writer = new BinaryWriter(output, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(CacheMagic);
                writer.Write(width);
                writer.Write(height);
                writer.Write(raw.Length);
            }

            using (var compressor = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
            {
                compressor.Write(raw, 0, raw.Length);
            }

            return output.ToArray();
        }

        private static byte[] Decode(string path, int expectedWidth, int expectedHeight)
        {
            using var input = File.OpenRead(path);
            using var reader = new BinaryReader(input, Encoding.UTF8, leaveOpen: true);
            if (reader.ReadUInt32() != CacheMagic) throw new InvalidDataException("Height cache signature is invalid.");
            int width = reader.ReadInt32();
            int height = reader.ReadInt32();
            int byteCount = reader.ReadInt32();
            int expectedBytes = checked(expectedWidth * expectedHeight * sizeof(ushort));
            if (width != expectedWidth || height != expectedHeight || byteCount != expectedBytes)
            {
                throw new InvalidDataException("Height cache dimensions do not match the material workspace.");
            }

            var raw = new byte[byteCount];
            using var decompressor = new DeflateStream(input, CompressionMode.Decompress);
            int offset = 0;
            while (offset < raw.Length)
            {
                int read = decompressor.Read(raw, offset, raw.Length - offset);
                if (read == 0) throw new EndOfStreamException("Height cache ended before the declared payload size.");
                offset += read;
            }

            if (decompressor.ReadByte() != -1) throw new InvalidDataException("Height cache contains trailing decompressed data.");
            return raw;
        }

        private static void UploadR16f(RenderTexture target, byte[] raw)
        {
            int expected = checked(target.width * target.height * sizeof(ushort));
            if (raw == null || raw.Length != expected) throw new InvalidDataException("R16F payload size is invalid.");
            var words = new ushort[raw.Length / 2];
            for (int index = 0; index < words.Length; index++)
            {
                words[index] = (ushort)(raw[index * 2] | raw[index * 2 + 1] << 8);
            }

            var upload = new Texture2D(target.width, target.height, TextureFormat.RHalf, false, true);
            try
            {
                upload.SetPixelData(words, 0);
                upload.Apply(false, true);
                Graphics.Blit(upload, target);
            }
            finally
            {
                UnityEngine.Object.Destroy(upload);
            }
        }

        private static RenderTexture CreateLayerTexture(int width, int height, string layerName)
        {
            var target = new RenderTexture(width, height, 0, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear)
            {
                name = $"NMD Height - {layerName}",
                enableRandomWrite = true,
                useMipMap = false,
                autoGenerateMips = false,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
            };
            if (!target.Create()) throw new InvalidOperationException("Could not allocate an R16F height layer.");
            return target;
        }

        private static void Clear(RenderTexture target)
        {
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                GL.Clear(false, true, Color.clear);
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        private void ReleaseAll()
        {
            foreach (RenderTexture texture in _activeLayers.Values)
            {
                texture.Release();
                UnityEngine.Object.Destroy(texture);
            }

            _activeLayers.Clear();
            DirtyLayerIds.Clear();
            _activeWorkspaceId = string.Empty;
        }

        private void ValidateActive(MaterialWorkspaceRecord workspace)
        {
            if (workspace == null) throw new ArgumentNullException(nameof(workspace));
            if (!string.Equals(workspace.workspaceId, _activeWorkspaceId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The requested workspace is not resident.");
            }
        }

        private string GetLayerPath(MaterialWorkspaceRecord workspace, HeightLayerRecord layer, bool assignEntry)
        {
            string workspaceId = SafeIdentifier(workspace.workspaceId);
            string layerId = SafeIdentifier(layer.layerId);
            string entry = layer.dataEntry;
            if (string.IsNullOrWhiteSpace(entry))
            {
                entry = $"materials/{workspaceId}/layers/{layerId}.r16f.deflate";
                if (assignEntry) layer.dataEntry = entry;
            }

            if (entry.IndexOf('\\') >= 0 || entry.StartsWith("/", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Height cache entry path is unsafe.");
            }

            string[] segments = entry.Split('/');
            for (int index = 0; index < segments.Length; index++)
            {
                if (segments[index].Length == 0 || segments[index] == "." || segments[index] == "..")
                {
                    throw new InvalidDataException("Height cache entry path is unsafe.");
                }
            }

            string relative = entry.Replace('/', Path.DirectorySeparatorChar);
            string full = Path.GetFullPath(Path.Combine(_cacheRoot, relative));
            string prefix = _cacheRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Height cache entry resolves outside the project cache.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(full));
            return full;
        }

        private static string SafeIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("Cache identifier is missing.");
            foreach (char character in value)
            {
                if (!char.IsLetterOrDigit(character) && character != '-' && character != '_')
                {
                    throw new InvalidDataException("Cache identifier contains unsafe characters.");
                }
            }

            return value;
        }

        private static void WriteAtomic(string finalPath, byte[] bytes)
        {
            string temporaryPath = finalPath + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temporaryPath, bytes);
                if (File.Exists(finalPath)) File.Replace(temporaryPath, finalPath, null);
                else File.Move(temporaryPath, finalPath);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(CompressedR16fWorkspaceResidency));
        }
    }
}
