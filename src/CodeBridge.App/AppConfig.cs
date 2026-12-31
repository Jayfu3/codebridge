using System.Text.Json;
using CodeBridge.Core;

namespace CodeBridge.App;

internal sealed class AppConfig
{
    public string Token { get; set; } = string.Empty;

    public int Port { get; set; } = BridgeServer.DefaultPort;

    /// <summary>ntfy-compatible relay server used for cross-network delivery.</summary>
    public string RelayBaseUrl { get; set; } = NtfyRelayClient.DefaultBaseUrl;

    /// <summary>Random, secret topic on the relay. Both the PC and the shortcut use it.</summary>
    public string RelayTopic { get; set; } = string.Empty;
}

internal static class ConfigStore
{
    private static readonly object Sync = new();

    public static AppConfig LoadOrCreate()
    {
        lock (Sync)
        {
            var config = new AppConfig();
            var needsSave = false;

            if (File.Exists(AppPaths.ConfigPath))
            {
                try
                {
                    var json = File.ReadAllText(AppPaths.ConfigPath);
                    var loaded = JsonSerializer.Deserialize<AppConfig>(json);
                    if (loaded is not null)
                    {
                        config.Token = loaded.Token?.Trim() ?? string.Empty;
                        config.Port = loaded.Port;
                        config.RelayBaseUrl = loaded.RelayBaseUrl ?? string.Empty;
                        config.RelayTopic = loaded.RelayTopic ?? string.Empty;
                    }
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    Log.Warn("配置文件无法读取，将重新生成：" + ex.GetType().Name);
                    TryBackupBrokenConfig();
                    needsSave = true;
                }
            }
            else
            {
                needsSave = true;
            }

            var token = new string(config.Token.Where(ch => !char.IsWhiteSpace(ch)).ToArray());
            if (token.Length < 16)
            {
                config.Token = BridgeServer.GenerateToken();
                needsSave = true;
                Log.Info("已生成新的配对令牌");
            }
            else
            {
                config.Token = token;
            }

            if (config.Port is < 1024 or > 65535)
            {
                config.Port = BridgeServer.DefaultPort;
                needsSave = true;
            }

            var rawBaseUrl = config.RelayBaseUrl;
            var normalizedBaseUrl = NtfyRelayClient.NormalizeBaseUrl(rawBaseUrl);
            if (!string.Equals(rawBaseUrl, normalizedBaseUrl, StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(rawBaseUrl))
                {
                    Log.Warn("中继服务器地址无效，已改回默认地址");
                }

                config.RelayBaseUrl = normalizedBaseUrl;
                needsSave = true;
            }

            var rawTopic = config.RelayTopic?.Trim() ?? string.Empty;
            if (!IsUsableTopic(rawTopic))
            {
                config.RelayTopic = NtfyRelayClient.NewTopic();
                needsSave = true;
            }
            else if (!string.Equals(rawTopic, config.RelayTopic, StringComparison.Ordinal))
            {
                config.RelayTopic = rawTopic;
                needsSave = true;
            }

            if (needsSave)
            {
                Save(config);
            }

            return config;
        }
    }

    public static bool IsUsableTopic(string? topic)
    {
        if (string.IsNullOrWhiteSpace(topic) || topic.Length > 64)
        {
            return false;
        }

        foreach (var ch in topic)
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    public static void Save(AppConfig config)
    {
        lock (Sync)
        {
            Directory.CreateDirectory(AppPaths.DataDirectory);
            var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
            var temp = AppPaths.ConfigPath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, AppPaths.ConfigPath, overwrite: true);
        }
    }

    private static void TryBackupBrokenConfig()
    {
        try
        {
            var backup = Path.Combine(AppPaths.DataDirectory, $"config.broken-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(AppPaths.ConfigPath, backup, overwrite: false);
        }
        catch (Exception)
        {
            // Losing a corrupt config backup must never prevent the app from starting.
        }
    }
}
