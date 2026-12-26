using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace GOS2Improve.Modules
{
    internal static class StoryCacheModule
    {
        internal struct SpriteKey : IEquatable<SpriteKey>
        {
            public readonly string Path;
            public readonly int Width;
            public readonly int Height;
            public readonly float PivotX;
            public readonly float PivotY;
            public readonly float Ppu;

            public SpriteKey(string path, int width, int height, Vector2 pivot, float ppu)
            {
                Path = path ?? string.Empty;
                Width = width;
                Height = height;
                PivotX = pivot.x;
                PivotY = pivot.y;
                Ppu = ppu;
            }

            public bool Equals(SpriteKey other)
            {
                return Width == other.Width
                    && Height == other.Height
                    && PivotX == other.PivotX
                    && PivotY == other.PivotY
                    && Ppu == other.Ppu
                    && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);
            }

            public override bool Equals(object obj)
            {
                return obj is SpriteKey && Equals((SpriteKey)obj);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = StringComparer.OrdinalIgnoreCase.GetHashCode(Path);
                    h = (h * 397) ^ Width;
                    h = (h * 397) ^ Height;
                    h = (h * 397) ^ PivotX.GetHashCode();
                    h = (h * 397) ^ PivotY.GetHashCode();
                    h = (h * 397) ^ Ppu.GetHashCode();
                    return h;
                }
            }
        }

        private sealed class CacheEntry
        {
            public SpriteKey Key;
            public Texture2D Texture;
            public Sprite Sprite;
            public long EstimatedBytes;
            public LinkedListNode<SpriteKey> LruNode;
        }

        private sealed class PreloadEntry
        {
            public string Path;
            public ResourceRequest Request;
            public Texture2D LoadedTexture;
            public long EstimatedBytes;
            public int Generation;
        }

        private static readonly Dictionary<SpriteKey, CacheEntry> _spriteCache = new Dictionary<SpriteKey, CacheEntry>();
        private static readonly LinkedList<SpriteKey> _lru = new LinkedList<SpriteKey>();
        private static readonly Dictionary<string, Texture2D> _texCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<int, SpriteKey> _visibleSlots = new Dictionary<int, SpriteKey>();
        private static readonly Dictionary<int, Image> _trackedImages = new Dictionary<int, Image>();
        private static readonly Dictionary<string, PreloadEntry> _preloads = new Dictionary<string, PreloadEntry>(StringComparer.OrdinalIgnoreCase);

        private static long _currentCacheBytes;
        private static long _currentPreloadBytes;
        private static int _preloadGeneration;
        private static bool _initialized;

        public static void Initialize(Harmony harmony)
        {
            if (_initialized) return;
            _initialized = true;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            GOS2ImprovePlugin.Log.LogInfo(string.Format(
                "[StoryCache] Active (cache={0}, preload={1}, budget={2}MiB, preloadBudget={3}MiB, lookahead={4})",
                GOS2ImprovePlugin.EnableSpriteCache.Value,
                GOS2ImprovePlugin.EnablePreload.Value,
                GOS2ImprovePlugin.SceneCacheBudgetMiB.Value,
                GOS2ImprovePlugin.PreloadBudgetMiB.Value,
                GOS2ImprovePlugin.PreloadLookaheadBlocks.Value));
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            ClearAll();
        }

        public static void ClearSlot(Image targetImage)
        {
            if (targetImage == null) return;
            int id = targetImage.GetInstanceID();
            _visibleSlots.Remove(id);
            _trackedImages.Remove(id);
        }

        public static void InvalidatePreloads()
        {
            _preloadGeneration++;
            _preloads.Clear();
            _currentPreloadBytes = 0;
        }

        public static void ClearAll()
        {
            InvalidatePreloads();

            foreach (KeyValuePair<int, Image> kv in _trackedImages)
            {
                Image img = kv.Value;
                if (img != null)
                {
                    img.sprite = null;
                }
            }
            _trackedImages.Clear();
            _visibleSlots.Clear();

            foreach (KeyValuePair<SpriteKey, CacheEntry> kv in _spriteCache)
            {
                if (kv.Value.Sprite != null)
                {
                    UnityEngine.Object.Destroy(kv.Value.Sprite);
                }
            }
            _spriteCache.Clear();
            _lru.Clear();
            _texCache.Clear();
            _currentCacheBytes = 0;
        }

        public static Texture2D ApplyTextureToImage(Image targetImage, string resourcePath, Vector2 pivot, float ppu, string scriptContext)
        {
            if (targetImage == null || string.IsNullOrEmpty(resourcePath))
            {
                return null;
            }

            bool useCache = GOS2ImprovePlugin.EnableSpriteCache.Value;
            int slotId = targetImage.GetInstanceID();

            Texture2D tex = LoadTexture(resourcePath, useCache);
            if (tex == null)
            {
                GOS2ImprovePlugin.Log.LogWarning(string.Format("[StoryCache] Missing texture '{0}' at {1}", resourcePath, scriptContext));
                return null;
            }

            SpriteKey key = new SpriteKey(resourcePath, tex.width, tex.height, pivot, ppu);

            if (useCache)
            {
                SpriteKey prevKey;
                if (_visibleSlots.TryGetValue(slotId, out prevKey) && prevKey.Equals(key))
                {
                    CacheEntry existing;
                    if (_spriteCache.TryGetValue(key, out existing) && existing.Sprite != null && targetImage.sprite == existing.Sprite)
                    {
                        TouchLru(existing);
                        TelemetryModule.RecordCacheHit();
                        return tex;
                    }
                }

                CacheEntry entry;
                if (_spriteCache.TryGetValue(key, out entry) && entry.Sprite != null)
                {
                    TouchLru(entry);
                    targetImage.sprite = entry.Sprite;
                    _visibleSlots[slotId] = key;
                    _trackedImages[slotId] = targetImage;
                    TelemetryModule.RecordCacheHit();
                    return tex;
                }

                Stopwatch sw = Stopwatch.StartNew();
                Sprite created = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), pivot, ppu);
                sw.Stop();
                TelemetryModule.RecordSpriteCreate(sw.Elapsed.TotalMilliseconds);

                long estBytes = EstimateTextureBytes(tex);
                CacheEntry newEntry = new CacheEntry
                {
                    Key = key,
                    Texture = tex,
                    Sprite = created,
                    EstimatedBytes = estBytes,
                    LruNode = _lru.AddFirst(key)
                };
                _spriteCache[key] = newEntry;
                _currentCacheBytes += estBytes;

                targetImage.sprite = created;
                _visibleSlots[slotId] = key;
                _trackedImages[slotId] = targetImage;

                EnforceCacheBudget();
                return tex;
            }
            else
            {
                Stopwatch sw = Stopwatch.StartNew();
                Sprite created = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), pivot, ppu);
                sw.Stop();
                TelemetryModule.RecordSpriteCreate(sw.Elapsed.TotalMilliseconds);
                targetImage.sprite = created;
                return tex;
            }
        }

        private static Texture2D LoadTexture(string resourcePath, bool useCache)
        {
            if (useCache)
            {
                Texture2D cached;
                if (_texCache.TryGetValue(resourcePath, out cached) && cached != null)
                {
                    return cached;
                }

                PreloadEntry pre;
                if (_preloads.TryGetValue(resourcePath, out pre))
                {
                    if (pre.LoadedTexture != null)
                    {
                        _texCache[resourcePath] = pre.LoadedTexture;
                        return pre.LoadedTexture;
                    }
                    if (pre.Request != null && pre.Request.isDone)
                    {
                        Texture2D doneTex = pre.Request.asset as Texture2D;
                        if (doneTex != null)
                        {
                            pre.LoadedTexture = doneTex;
                            _texCache[resourcePath] = doneTex;
                            return doneTex;
                        }
                    }
                }
            }

            Stopwatch sw = Stopwatch.StartNew();
            Texture2D tex = Resources.Load(resourcePath) as Texture2D;
            sw.Stop();
            TelemetryModule.RecordLoad(sw.Elapsed.TotalMilliseconds);

            if (tex != null && useCache)
            {
                _texCache[resourcePath] = tex;
            }
            return tex;
        }

        public static void ScheduleLookaheadPreload(string[] splitText, int startIndex, string mode, string eventNo)
        {
            if (!GOS2ImprovePlugin.EnablePreload.Value || splitText == null || startIndex < 0)
            {
                return;
            }

            long preloadBudget = (long)Math.Max(1, GOS2ImprovePlugin.PreloadBudgetMiB.Value) * 1048576L;
            int maxBlocks = Math.Max(1, GOS2ImprovePlugin.PreloadLookaheadBlocks.Value);
            int gen = _preloadGeneration;

            // Prune completed preload accounting
            RecomputePreloadUsage(gen);

            int blocksSeen = 0;
            for (int i = startIndex; i < splitText.Length && blocksSeen < maxBlocks; i++)
            {
                string raw = splitText[i];
                if (string.IsNullOrEmpty(raw)) continue;
                string line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;

                if (line[0] == '@')
                {
                    string[] parts = line.Substring(1).Split(':');
                    if (parts.Length < 2) continue;
                    string op = parts[0];

                    // Never preload across terminal transitions or unresolved branches
                    if (op == "Event")
                    {
                        string ev = parts[1];
                        if (ev == "NextScene" || ev == "GotoTitle"
                            || ev.StartsWith("OnFinishSelect", StringComparison.Ordinal)
                            || ev.StartsWith("ChoiceText", StringComparison.Ordinal))
                        {
                            break;
                        }
                        if ((ev == "OnImage" || ev == "OnImageOnBack") && parts.Length >= 3)
                        {
                            TryQueuePreload("Image/01_Scenario/" + parts[2], preloadBudget, gen);
                        }
                    }
                    else if (op == "Img")
                    {
                        if (mode == "Intro" && parts.Length >= 3 && parts[2] != "Delete")
                        {
                            TryQueuePreload("Image/01_Scenario/" + parts[2], preloadBudget, gen);
                        }
                        else if ((mode == "OP" || mode == "Event") && parts[1] != "Delete")
                        {
                            TryQueuePreload("Image/02_CG/" + eventNo + "/" + parts[1], preloadBudget, gen);
                        }
                    }
                    else if (op == "Name")
                    {
                        if (mode == "Intro" && parts.Length >= 3 && parts[1] != "Delete" && parts[2] != "Delete")
                        {
                            TryQueuePreload("Image/04_Name/" + parts[2], preloadBudget, gen);
                        }
                        else if ((mode == "OP" || mode == "Event") && parts[1] != "Delete")
                        {
                            TryQueuePreload("Image/04_Name/" + parts[1], preloadBudget, gen);
                        }
                    }
                }
                else
                {
                    blocksSeen++;
                }
            }
        }

        private static void TryQueuePreload(string path, long budgetBytes, int gen)
        {
            if (string.IsNullOrEmpty(path)) return;
            if (_texCache.ContainsKey(path)) return;
            if (_preloads.ContainsKey(path)) return;
            if (_currentPreloadBytes >= budgetBytes) return;

            ResourceRequest req = Resources.LoadAsync(path, typeof(Texture2D));
            if (req == null) return;

            PreloadEntry entry = new PreloadEntry
            {
                Path = path,
                Request = req,
                EstimatedBytes = 2L * 1048576L, // conservative placeholder until loaded
                Generation = gen
            };
            _preloads[path] = entry;
            _currentPreloadBytes += entry.EstimatedBytes;
        }

        private static void RecomputePreloadUsage(int currentGen)
        {
            long total = 0;
            List<string> stale = null;
            foreach (KeyValuePair<string, PreloadEntry> kv in _preloads)
            {
                PreloadEntry p = kv.Value;
                if (p.Generation != currentGen)
                {
                    if (stale == null) stale = new List<string>();
                    stale.Add(kv.Key);
                    continue;
                }
                if (p.LoadedTexture == null && p.Request != null && p.Request.isDone)
                {
                    Texture2D tex = p.Request.asset as Texture2D;
                    if (tex != null)
                    {
                        p.LoadedTexture = tex;
                        p.EstimatedBytes = EstimateTextureBytes(tex);
                    }
                    else
                    {
                        p.EstimatedBytes = 0;
                    }
                }
                total += p.EstimatedBytes;
            }
            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++) _preloads.Remove(stale[i]);
            }
            _currentPreloadBytes = total;
        }

        private static void TouchLru(CacheEntry entry)
        {
            if (entry.LruNode != null && entry.LruNode.List == _lru)
            {
                _lru.Remove(entry.LruNode);
                _lru.AddFirst(entry.LruNode);
            }
        }

        private static void EnforceCacheBudget()
        {
            long budgetBytes = (long)Math.Max(8, GOS2ImprovePlugin.SceneCacheBudgetMiB.Value) * 1048576L;
            if (_currentCacheBytes <= budgetBytes) return;

            HashSet<SpriteKey> pinned = new HashSet<SpriteKey>(_visibleSlots.Values);
            LinkedListNode<SpriteKey> node = _lru.Last;

            while (node != null && _currentCacheBytes > budgetBytes)
            {
                LinkedListNode<SpriteKey> prev = node.Previous;
                SpriteKey key = node.Value;

                if (!pinned.Contains(key))
                {
                    CacheEntry entry;
                    if (_spriteCache.TryGetValue(key, out entry))
                    {
                        if (entry.Sprite != null)
                        {
                            UnityEngine.Object.Destroy(entry.Sprite);
                        }
                        _currentCacheBytes -= entry.EstimatedBytes;
                        if (_currentCacheBytes < 0) _currentCacheBytes = 0;
                        _spriteCache.Remove(key);
                        _texCache.Remove(key.Path);
                    }
                    _lru.Remove(node);
                }

                node = prev;
            }
        }

        private static long EstimateTextureBytes(Texture2D tex)
        {
            if (tex == null) return 0;
            long pixels = (long)tex.width * (long)tex.height;
            double bpp;
            switch (tex.format)
            {
                case TextureFormat.DXT1:
                case TextureFormat.ETC_RGB4:
                case TextureFormat.ETC2_RGB:
                    bpp = 0.5;
                    break;
                case TextureFormat.DXT5:
                case TextureFormat.BC7:
                case TextureFormat.ETC2_RGBA8:
                    bpp = 1.0;
                    break;
                case TextureFormat.RGB24:
                    bpp = 3.0;
                    break;
                default:
                    bpp = 4.0;
                    break;
            }
            double mipFactor = tex.mipmapCount > 1 ? 1.3333 : 1.0;
            return (long)(pixels * bpp * mipFactor);
        }
    }
}
