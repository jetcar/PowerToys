// Copyright (c) Microsoft Corporation.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Reflection;
using System.Text.Json;
using System.Threading;

namespace Microsoft.PowerToys.Settings.UI.Library
{
    public interface ICmdLineRepresentable
    {
        bool TryToCmdRepresentable(out string result);

        public static bool TryParseFromCmdFor(Type type, string command, out object result)
        {
            MethodInfo method = type.GetMethod("TryParseFromCmd", BindingFlags.Public | BindingFlags.Static);
            if (method is null)
            {
                result = null;
                return false;
            }

            object[] arguments = { command, null };
            bool parsed = method.Invoke(null, arguments) is true;
            result = arguments[1];
            return parsed;
        }
    }

    public sealed class MouseWithoutBordersSettings
    {
        public const string ModuleName = "MouseWithoutBorders";
        public string Name { get; set; } = ModuleName;
        public string Version { get; set; } = "1.1";
        public MouseWithoutBordersProperties Properties { get; set; } = new MouseWithoutBordersProperties();
        public string ToSnapshotJson() => JsonSerializer.Serialize(this, JsonOptions);
        public void Save(SettingsUtils settingsUtils) => settingsUtils.SaveSettings(ToSnapshotJson(), ModuleName);

        internal static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            MaxDepth = 0,
            IncludeFields = true,
            PropertyNameCaseInsensitive = true,
        };
    }

    public class SettingsUtils
    {
        public static SettingsUtils Default { get; } = new SettingsUtils();

        public virtual T GetSettingsOrDefault<T>(string moduleName, string fileName = "settings.json") where T : new()
        {
            string path = GetSettingsFilePath(moduleName, fileName);
            try
            {
                if (File.Exists(path))
                {
                    T value = JsonSerializer.Deserialize<T>(File.ReadAllText(path).Trim('\0'), MouseWithoutBordersSettings.JsonOptions);
                    if (value is not null)
                    {
                        return value;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"Unable to read settings '{path}': {ex.Message}");
            }

            T defaults = new T();
            SaveSettings(JsonSerializer.Serialize(defaults, MouseWithoutBordersSettings.JsonOptions), moduleName, fileName);
            return defaults;
        }

        public bool SettingsExists(string moduleName = "", string fileName = "settings.json") => File.Exists(GetSettingsFilePath(moduleName, fileName));

        public virtual void SaveSettings(string jsonSettings, string moduleName = "", string fileName = "settings.json")
        {
            string path = GetSettingsFilePath(moduleName, fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, jsonSettings);
            File.Move(temporaryPath, path, true);
        }

        public string GetSettingsFilePath(string moduleName = "", string fileName = "settings.json")
        {
            string configuredRoot = Environment.GetEnvironmentVariable("MWB_USER_LOCAL_APP_DATA");
            if (string.IsNullOrWhiteSpace(configuredRoot))
            {
                configuredRoot = Utilities.Helper.UserLocalAppDataPath;
            }

            string root = string.IsNullOrWhiteSpace(configuredRoot)
                ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                : Path.GetFullPath(configuredRoot);
            return Path.Combine(root, "Microsoft", "PowerToys", moduleName, fileName);
        }
    }
}

namespace Microsoft.PowerToys.Settings.UI.Library.Utilities
{
    public static class Helper
    {
        public static string UserLocalAppDataPath { get; set; } = string.Empty;

        public static IFileSystemWatcher GetFileWatcher(string moduleName, string fileName, Action callback)
        {
            string root = string.IsNullOrWhiteSpace(UserLocalAppDataPath) ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : UserLocalAppDataPath;
            string directory = Path.Combine(root, "Microsoft", "PowerToys", moduleName);
            Directory.CreateDirectory(directory);
            var watcher = new FileSystem().FileSystemWatcher.New(directory, fileName);
            watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
            watcher.EnableRaisingEvents = true;
            watcher.Changed += (_, _) => callback();
            watcher.Created += (_, _) => callback();
            watcher.Renamed += (_, _) => callback();
            return watcher;
        }

        public static string GetKeyName(uint key) => key is >= 0x30 and <= 0x5A ? ((char)key).ToString() : $"0x{key:X2}";

        public static uint GetKeyValue(string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return 0;
            }

            string normalized = key.Trim();
            if (normalized.Length == 1)
            {
                return char.ToUpperInvariant(normalized[0]);
            }

            return normalized.ToUpperInvariant() switch
            {
                "TAB" => 0x09,
                "ENTER" => 0x0D,
                "ESC" or "ESCAPE" => 0x1B,
                "SPACE" => 0x20,
                "LEFT" => 0x25,
                "UP" => 0x26,
                "RIGHT" => 0x27,
                "DOWN" => 0x28,
                _ => 0,
            };
        }
    }
}

namespace Microsoft.PowerToys.Telemetry
{
    public static class PowerToysTelemetry
    {
        public static TelemetryLog Log { get; } = new TelemetryLog();
        public sealed class TelemetryLog { public void WriteEvent(object _) { } }
    }

    public sealed class ETWTrace : IDisposable { public void Dispose() { } }
}

namespace ManagedCommon
{
    public static class RunnerHelper { public static void WaitForPowerToysRunnerExitFallback(Action _) { } }

    public static class Logger
    {
        private static readonly object LogLock = new object();
        private static readonly ConcurrentQueue<string> PendingLines = new ConcurrentQueue<string>();
        private static readonly AutoResetEvent LogSignal = new AutoResetEvent(false);
        private const int MaxPendingLines = 10000;
        private static int pendingLineCount;
        private static string logPath;

        static Logger()
        {
            var writer = new Thread(WriteLoop)
            {
                IsBackground = true,
                Name = "Mouse Without Borders log writer",
            };
            writer.Start();
            AppDomain.CurrentDomain.ProcessExit += (_, _) => FlushPending();
        }

        public static void InitializeLogger(string _) => EnsureLogPath();
        public static void LogInfo(string message) => Write("Info", message, string.Empty, string.Empty, 0);
        public static void LogInfo(string message, string memberName, string sourceFilePath, int sourceLineNumber) => Write("Info", message, memberName, sourceFilePath, sourceLineNumber);
        public static void LogError(string message) => Write("Error", message, string.Empty, string.Empty, 0);

        private static void Write(string level, string message, string memberName, string sourceFilePath, int sourceLineNumber)
        {
            Debug.WriteLine(message);
            string source = string.IsNullOrEmpty(sourceFilePath) ? string.Empty : Path.GetFileName(sourceFilePath);
            string context = string.IsNullOrEmpty(memberName) ? string.Empty : $" [{source}:{memberName}:{sourceLineNumber}]";
            while (Volatile.Read(ref pendingLineCount) >= MaxPendingLines && PendingLines.TryDequeue(out _))
            {
                Interlocked.Decrement(ref pendingLineCount);
            }

            PendingLines.Enqueue($"{DateTime.Now:O} [{level}]{context} {message}{Environment.NewLine}");
            Interlocked.Increment(ref pendingLineCount);
            LogSignal.Set();
        }

        private static void WriteLoop()
        {
            while (true)
            {
                LogSignal.WaitOne();
                FlushPending();
            }
        }

        private static void FlushPending()
        {
            if (PendingLines.IsEmpty)
            {
                return;
            }

            try
            {
                string path = EnsureLogPath();
                lock (LogLock)
                {
                    using var writer = File.AppendText(path);
                    while (PendingLines.TryDequeue(out string line))
                    {
                        Interlocked.Decrement(ref pendingLineCount);
                        writer.Write(line);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                Debug.WriteLine(ex.Message);
            }
        }

        private static string EnsureLogPath()
        {
            if (!string.IsNullOrEmpty(logPath))
            {
                return logPath;
            }

            lock (LogLock)
            {
                if (!string.IsNullOrEmpty(logPath))
                {
                    return logPath;
                }

                string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string directory = Path.Combine(root, "MouseWithoutBorders", "Logs");
                try
                {
                    Directory.CreateDirectory(directory);
                }
                catch (UnauthorizedAccessException)
                {
                    directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MouseWithoutBorders", "Logs");
                    Directory.CreateDirectory(directory);
                }

                logPath = Path.Combine(directory, $"MouseWithoutBorders-{Environment.ProcessId}.log");
                return logPath;
            }
        }
    }
}

namespace PowerToys.Interop
{
    public static class Constants
    {
        public static string MWBToggleEasyMouseEvent() => "Local\\MouseWithoutBorders.ToggleEasyMouse";
        public static string MWBReconnectEvent() => "Local\\MouseWithoutBorders.Reconnect";
    }
}

namespace MouseWithoutBorders.Telemetry
{
    public sealed class MouseWithoutBordersStartedEvent { }
    public sealed class MouseWithoutBordersOldUIReconfigureEvent { }
    public sealed class MouseWithoutBordersOldUIQuitEvent { }
    public sealed class MouseWithoutBordersOldUIOpenedEvent { }
    public sealed class MouseWithoutBordersDragAndDropEvent { }
    public sealed class MouseWithoutBordersClipboardFileTransferEvent { }
    public sealed class MouseWithoutBordersMultipleModeEvent { }
}

namespace PowerToys.GPOWrapper
{
    public enum GpoRuleConfigured { WrongValue = -3, Unavailable = -2, NotConfigured = -1, Disabled = 0, Enabled = 1 }

    public static class GPOWrapper
    {
        public static GpoRuleConfigured GetConfiguredMouseWithoutBordersEnabledValue() => GpoRuleConfigured.NotConfigured;
        public static GpoRuleConfigured GetConfiguredMwbAllowServiceModeValue() => GpoRuleConfigured.NotConfigured;
        public static GpoRuleConfigured GetConfiguredMwbClipboardSharingEnabledValue() => GpoRuleConfigured.NotConfigured;
        public static GpoRuleConfigured GetConfiguredMwbDisableUserDefinedIpMappingRulesValue() => GpoRuleConfigured.NotConfigured;
        public static GpoRuleConfigured GetConfiguredMwbDisallowBlockingScreensaverValue() => GpoRuleConfigured.NotConfigured;
        public static GpoRuleConfigured GetConfiguredMwbFileTransferEnabledValue() => GpoRuleConfigured.NotConfigured;
        public static GpoRuleConfigured GetConfiguredMwbSameSubnetOnlyValue() => GpoRuleConfigured.NotConfigured;
        public static GpoRuleConfigured GetConfiguredMwbUseOriginalUserInterfaceValue() => GpoRuleConfigured.NotConfigured;
        public static GpoRuleConfigured GetConfiguredMwbValidateRemoteIpValue() => GpoRuleConfigured.NotConfigured;
        public static string GetConfiguredMwbPolicyDefinedIpMappingRules() => string.Empty;
    }
}
