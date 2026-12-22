using System;
using System.IO;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace RoutinIsland {
    internal sealed class Usage {
        public string planName { get; set; }
        public decimal? weeklyLimitUsd { get; set; }
        public decimal? weeklyUsedUsd { get; set; }
        public decimal? weeklyRemainingUsd { get; set; }
        public decimal? monthlyLimitUsd { get; set; }
        public decimal? monthlyUsedUsd { get; set; }
        public decimal? monthlyRemainingUsd { get; set; }
        public string weekWindowEndAt { get; set; }
        public string monthWindowEndAt { get; set; }
        public decimal? totalTokens { get; set; }
        public decimal? consumedTokens { get; set; }
        public decimal? remainingTokens { get; set; }
        public bool Tokens => totalTokens > 0 && !(weeklyLimitUsd > 0);
        public bool Unlimited => monthlyLimitUsd <= 0;
        public static Usage Parse(string json) {
            if (json.Trim() == "null") return null;
            var v = new JavaScriptSerializer().Deserialize<Usage>(json);
            if (v == null || string.IsNullOrWhiteSpace(v.planName)) throw new FormatException();
            if (v.Tokens) {
                if (!v.consumedTokens.HasValue || !v.remainingTokens.HasValue) throw new FormatException();
            } else if (!(v.weeklyLimitUsd > 0) || !v.weeklyUsedUsd.HasValue ||
                !v.weeklyRemainingUsd.HasValue || !v.monthlyLimitUsd.HasValue ||
                (!v.Unlimited && (!v.monthlyUsedUsd.HasValue || !v.monthlyRemainingUsd.HasValue))) {
                throw new FormatException();
            }
            return v;
        }
        public static string Reset(string value) {
            DateTimeOffset when;
            if (!DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out when)) return "重置时间未提供";
            return when.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture) + " 重置";
        }
        public static string Amount(decimal? value, bool tokens = false) {
            if (!value.HasValue) return "—";
            return (tokens ? "" : "$") + value.Value.ToString(tokens ? "N0" : "N2", CultureInfo.InvariantCulture);
        }
        public static double Fraction(decimal left, decimal limit) =>
            limit > 0 ? Math.Max(0, Math.Min(1, (double)left / (double)limit)) : 0;
    }

    internal sealed class QueryError : Exception {
        public readonly bool Invalid;
        public readonly bool Limited;
        public QueryError(string text, bool invalid = false, bool limited = false) : base(text) {
            Invalid = invalid; Limited = limited;
        }
    }

    internal static class Routin {
        public const string Plans = "https://routin.ai/dashboard/plans";
        const string Endpoint = "https://api.routin.ai/plan/v1/usage";
#if TEST
        internal static HttpClient Client = NewClient();
#else
        static readonly HttpClient Client = NewClient();
#endif
        static HttpClient NewClient() => new HttpClient(new HttpClientHandler {
            AllowAutoRedirect = false, UseCookies = false
        }) { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1024 * 1024 };

        public static bool Valid(string key) => key != null && Regex.IsMatch(key, @"\Aplan-[!-~]{1,1000}\z");

        public static async Task<Usage> Query(string key) {
            if (!Valid(key)) throw new QueryError("请填写 plan- 开头的订阅密钥", true);
            try {
                using (var req = new HttpRequestMessage(HttpMethod.Get, Endpoint)) {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                    req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
                    using (var res = await Client.SendAsync(req).ConfigureAwait(false)) {
                        int code = (int)res.StatusCode;
                        if (code == 401 || code == 403) throw new QueryError("密钥无效或无权限，请重新连接", true);
                        if (code == 429) throw new QueryError("请求频繁，稍后重试", limited:true);
                        if (code != 200) throw new QueryError("服务暂不可用 · " + code);
                        var data = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
                        try { return Usage.Parse(data); }
                        catch (Exception) { throw new QueryError("无法识别返回的用量数据"); }
                    }
                }
            } catch (QueryError) { throw; }
            catch (TaskCanceledException) { throw new QueryError("连接超时，请稍后重试"); }
            catch (Exception) { throw new QueryError("连接失败，请检查网络"); }
        }
    }

    internal static class Local {
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "RoutinIsland");
        static readonly string KeyPath = Path.Combine(Folder, "subscription.dat");
        public static string Read() {
            if (!File.Exists(KeyPath)) return null;
            byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), null, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(bytes); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }
        public static void Save(string key) {
            if (key == null) { File.Delete(KeyPath); return; }
            Directory.CreateDirectory(Folder);
            byte[] bytes = Encoding.UTF8.GetBytes(key);
            try {
                string temp = KeyPath + ".tmp";
                File.WriteAllBytes(temp, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
                if (File.Exists(KeyPath)) File.Replace(temp, KeyPath, null);
                else File.Move(temp, KeyPath);
            } finally { Array.Clear(bytes, 0, bytes.Length); }
        }
    }
}
