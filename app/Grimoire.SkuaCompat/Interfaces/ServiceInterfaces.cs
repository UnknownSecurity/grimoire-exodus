using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Skua.Core.Models;
using Skua.Core.Models.Quests;

namespace Skua.Core.Interfaces.Services
{
    public class IAuraMonitorService
    {
        internal Skua.Core.Backends.ISkuaBackend Backend { get; set; }
    }

    public class ILogService
    {
        private const int MaxEntriesPerType = 5000;
        private readonly object _sync = new object();
        private readonly Dictionary<LogType, List<string>> _logs = new Dictionary<LogType, List<string>>();

        public virtual List<string> GetLogs(LogType type)
        {
            lock (_sync)
            {
                List<string> entries;
                if (!_logs.TryGetValue(type, out entries))
                    return new List<string>();

                return new List<string>(entries);
            }
        }

        public virtual void ScriptLog(string message)
        {
            Append(LogType.Script, message);
        }

        public virtual void DebugLog(string message)
        {
            Append(LogType.Debug, message);
        }

        private void Append(LogType type, string message)
        {
            lock (_sync)
            {
                List<string> entries;
                if (!_logs.TryGetValue(type, out entries))
                {
                    entries = new List<string>();
                    _logs[type] = entries;
                }

                entries.Add(message ?? string.Empty);
                if (entries.Count > MaxEntriesPerType)
                    entries.RemoveAt(0);
            }
        }
    }

    /// <summary>
    /// Quest verisi yukleyici. Headless ortamda dosyadan JSON okur ve bellek ici onbellek tutar;
    /// ag cagrisi yapmaz.
    /// </summary>
    public class IQuestDataLoaderService
    {
        private readonly object _sync = new object();
        private readonly Dictionary<string, List<QuestData>> _cache = new Dictionary<string, List<QuestData>>(StringComparer.OrdinalIgnoreCase);

        public virtual Task<List<QuestData>> GetFromFileAsync(string fileName, bool forceUpdate = false)
        {
            if (string.IsNullOrWhiteSpace(fileName))
                return Task.FromResult(new List<QuestData>());

            string key = fileName;
            if (!forceUpdate)
            {
                lock (_sync)
                {
                    List<QuestData> cached;
                    if (_cache.TryGetValue(key, out cached))
                        return Task.FromResult(new List<QuestData>(cached));
                }
            }

            List<QuestData> loaded = ReadFile(fileName);
            lock (_sync)
                _cache[key] = loaded;

            return Task.FromResult(new List<QuestData>(loaded));
        }

        public virtual Task<List<QuestData>> UpdateAsync(string fileName, bool all, IProgress<string> progress, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return Task.FromCanceled<List<QuestData>>(token);

            if (progress != null)
                progress.Report("Quest verisi yenileniyor: " + (fileName ?? string.Empty));

            if (string.IsNullOrWhiteSpace(fileName))
                return Task.FromResult(new List<QuestData>());

            if (token.IsCancellationRequested)
                return Task.FromCanceled<List<QuestData>>(token);

            List<QuestData> loaded = ReadFile(fileName);
            lock (_sync)
                _cache[fileName] = loaded;

            return Task.FromResult(new List<QuestData>(loaded));
        }

        public virtual Task<List<QuestData>> UpdateRangeAsync(string fileName, int startId, int endId, IProgress<string> progress, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return Task.FromCanceled<List<QuestData>>(token);

            if (progress != null)
                progress.Report("Quest araligi yenileniyor: " + startId + "-" + endId);

            if (string.IsNullOrWhiteSpace(fileName))
                return Task.FromResult(new List<QuestData>());

            List<QuestData> loaded = ReadFile(fileName);
            var range = new List<QuestData>();
            foreach (QuestData quest in loaded)
            {
                if (quest != null && quest.ID >= startId && quest.ID <= endId)
                    range.Add(quest);
            }

            lock (_sync)
                _cache[fileName] = loaded;

            return Task.FromResult(range);
        }

        public virtual void ClearCache()
        {
            lock (_sync)
                _cache.Clear();
        }

        private static List<QuestData> ReadFile(string fileName)
        {
            try
            {
                if (!File.Exists(fileName))
                    return new List<QuestData>();

                string text = File.ReadAllText(fileName);
                List<QuestData> parsed = JsonConvert.DeserializeObject<List<QuestData>>(text);
                return parsed ?? new List<QuestData>();
            }
            catch (Exception)
            {
                return new List<QuestData>();
            }
        }
    }

    /// <summary>Tema uygulama. Headless ortamda sadece secimi kaydeder.</summary>
    public class IThemeService
    {
        public virtual bool? AppliedDark { get; protected set; }

        public virtual void ApplyBaseTheme(bool dark)
        {
            AppliedDark = dark;
        }
    }

    public class IClientFilesService { }

    /// <summary>
    /// Diyalog servisi. Headless ortamda pencere acilmaz; son istek kaydedilir ve null doner.
    /// </summary>
    public class IDialogService
    {
        public virtual object LastViewModel { get; protected set; }
        public virtual string LastTitle { get; protected set; }
        public virtual Action<object> LastCallback { get; protected set; }

        public virtual bool? ShowDialog<TViewModel>(TViewModel viewModel)
        {
            LastViewModel = viewModel;
            LastTitle = null;
            LastCallback = null;
            return null;
        }

        public virtual bool? ShowDialog<TViewModel>(TViewModel viewModel, string title)
        {
            LastViewModel = viewModel;
            LastTitle = title;
            LastCallback = null;
            return null;
        }

        public virtual bool? ShowDialog<TViewModel>(TViewModel viewModel, Action<TViewModel> callback)
        {
            LastViewModel = viewModel;
            LastTitle = null;
            LastCallback = callback == null ? null : new Action<object>(o => callback((TViewModel)o));
            return null;
        }
    }

    public class IMapService { }
    public class IProcessService { }
    public class IGetScriptsService { }
    public class IGrabberService { }
    public class IJunkService { }
    public class ISettingsService { }
}
