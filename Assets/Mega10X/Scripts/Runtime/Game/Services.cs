using System.Collections;
using System.Globalization;
using System.Text;
using Mega10X.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace Mega10X
{
    /// <summary>The admin-saved RTP config lives in PlayerPrefs (the web build used localStorage, same key).</summary>
    public class PlayerPrefsConfigStore : IConfigStore
    {
        public string Load(string key) { return PlayerPrefs.HasKey(key) ? PlayerPrefs.GetString(key) : null; }

        public void Save(string key, string value)
        {
            PlayerPrefs.SetString(key, value);
            PlayerPrefs.Save();
        }
    }

    /// <summary>
    /// Fire-and-forget spin record for the admin dashboard (POST /api/games/mega-10x-pay/spin-log),
    /// exactly what the web build sent. Never influences gameplay; skipped when no backend is set.
    /// </summary>
    public static class SpinLogger
    {
        public static void Log(MonoBehaviour host, string apiBaseUrl, double betAmount, SpinResult result)
        {
            if (string.IsNullOrEmpty(apiBaseUrl) || host == null) return;
            host.StartCoroutine(Post(apiBaseUrl.TrimEnd('/') + "/api/games/" + Mega10xEngine.GameId + "/spin-log", Payload(betAmount, result)));
        }

        private static string Num(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }

        private static string Payload(double betAmount, SpinResult r)
        {
            var sb = new StringBuilder();
            sb.Append("{\"betAmount\":").Append(Num(betAmount));
            sb.Append(",\"winAmount\":").Append(Num(r.WinAmount));
            sb.Append(",\"reelSymbols\":[");
            for (int i = 0; i < r.Reels.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('[');
                for (int j = 0; j < r.Reels[i].Length; j++)
                {
                    if (j > 0) sb.Append(',');
                    sb.Append('"').Append(r.Reels[i][j]).Append('"');
                }
                sb.Append(']');
            }
            sb.Append("],\"balanceAfter\":").Append(Num(r.Balance));
            sb.Append(",\"rewardId\":").Append(r.RewardId == null ? "null" : "\"" + r.RewardId + "\"");
            sb.Append(",\"tier\":null}");
            return sb.ToString();
        }

        private static IEnumerator Post(string url, string json)
        {
            using (var req = new UnityWebRequest(url, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 10;
                yield return req.SendWebRequest();
                // failures are ignored on purpose, like the web build's .catch(() => {})
            }
        }
    }
}
