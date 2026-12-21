using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json; // 如果报错，请引用 System.Text.Json NuGet包，或改用 Newtonsoft

namespace SlimMonitor.src.Core
{
    // === 数据模型 ===
    public class TrafficData
    {
        // Key格式: "2023-10-27"
        public Dictionary<string, DailyRecord> History { get; set; } = new Dictionary<string, DailyRecord>();
    }

    public class DailyRecord
    {
        public long Upload { get; set; }
        public long Download { get; set; }
    }

    // === 管理器 (静态单例) ===
    public static class TrafficLogger
    {
        private static readonly string _filePath = Path.Combine(AppPaths.Data, "TrafficHistory.json");
        private static readonly string _backupPath = Path.Combine(AppPaths.Data, "TrafficHistory.json.bak");
        private static readonly string _tempPath = Path.Combine(AppPaths.Data, "TrafficHistory.json.tmp");
        private static readonly object _ioLock = new object(); // 文件锁
        private static readonly object _dataLock = new object(); // 数据锁
        // ====== 新增缓存字段 ======
        private static bool _dirty;
        private static DateTime _cachedDate;
        private static string _cachedDateKey = "";

        private static TrafficData Data { get; set; } = new TrafficData();

        // 启动时加载
        public static void Load()
        {
            lock (_ioLock)
            {
                TrafficData loaded = TryLoadFile(_filePath) ?? TryLoadFile(_backupPath) ?? new TrafficData();
                loaded.History ??= new Dictionary<string, DailyRecord>();
                lock (_dataLock)
                {
                    Data = loaded;
                }
            }
        }

        private static TrafficData? TryLoadFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;

                string json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<TrafficData>(json) ?? new TrafficData();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TrafficLogger] 读取历史流量失败: {path}, {ex.Message}");
                return null;
            }
        }

        private static TrafficData CloneDataUnsafe()
        {
            Data.History ??= new Dictionary<string, DailyRecord>();
            return new TrafficData
            {
                History = Data.History.ToDictionary(
                    kv => kv.Key,
                    kv => new DailyRecord
                    {
                        Upload = kv.Value?.Upload ?? 0,
                        Download = kv.Value?.Download ?? 0
                    })
            };
        }

        private static void AtomicWrite(string json)
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            File.WriteAllText(_tempPath, json);

            if (File.Exists(_filePath))
            {
                try { File.Copy(_filePath, _backupPath, true); }
                catch (Exception ex) { Debug.WriteLine($"[TrafficLogger] 写入备份失败: {ex.Message}"); }
            }

            File.Move(_tempPath, _filePath, true);
        }

        private static void CleanupTempFile()
        {
            try
            {
                if (File.Exists(_tempPath)) File.Delete(_tempPath);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[TrafficLogger] 清理临时文件失败: {ex.Message}");
            }
        }

        private static string? SerializeSnapshot()
        {
            TrafficData snapshot;
            lock (_dataLock)
            {
                if (!_dirty) return null;
                _dirty = false;
                snapshot = CloneDataUnsafe();
            }
            return JsonSerializer.Serialize(snapshot, Options);
        }

        private static DailyRecord GetOrCreateTodayRecordUnsafe(string key)
        {
            Data.History ??= new Dictionary<string, DailyRecord>();
            if (!Data.History.TryGetValue(key, out var record) || record == null)
            {
                record = new DailyRecord();
                Data.History[key] = record;
            }
            return record;
        }

        internal static Dictionary<string, DailyRecord> Snapshot()
        {
            lock (_dataLock) return CloneDataUnsafe().History;
        }

        internal static void ClearHistory()
        {
            lock (_dataLock) { Data.History.Clear(); _dirty = true; }
            Save();
        }

        private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
        private static int _saving;
        internal static void SaveInBackground()
        {
            if (Interlocked.Exchange(ref _saving, 1) != 0) return;
            _ = Task.Run(() =>
            {
                try { Save(); }
                finally { Volatile.Write(ref _saving, 0); }
            });
        }

        private static string GetTodayKey()
        {
            lock (_dataLock)
            {
                var today = DateTime.Today;
                if (today != _cachedDate)
                {
                    _cachedDate = today;
                    _cachedDateKey = today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                }
                return _cachedDateKey;
            }
        }

        public static void Save()
        {
            lock (_ioLock)
            {
                try
                {
                    if (SerializeSnapshot() is string json) AtomicWrite(json);
                }
                catch (Exception ex)
                {
                    lock (_dataLock) _dirty = true;
                    Debug.WriteLine($"[TrafficLogger] 保存历史流量失败: {ex.Message}");
                    CleanupTempFile();
                }
            }
        }

        // 核心：累加数据
        public static void AddTraffic(long upBytes, long downBytes)
        {
            if (upBytes == 0 && downBytes == 0) return;
            string key = GetTodayKey();

            lock (_dataLock)
            {
                var record = GetOrCreateTodayRecordUnsafe(key);
                record.Upload += upBytes;
                record.Download += downBytes;
                _dirty = true;
            }
        }

        // 获取今日数据 (供 UI 显示)
        public static (long up, long down) GetTodayStats()
        {
            string key = GetTodayKey();
            lock (_dataLock)
            {
                Data.History ??= new Dictionary<string, DailyRecord>();
                if (Data.History.TryGetValue(key, out var rec))
                {
                    return (rec.Upload, rec.Download);
                }
            }
            return (0, 0);
        }
    }
}
