using System;
using System.Collections.Generic;

namespace DavDisk
{
    public sealed class QuotaInfo
    {
        public long? Total { get; private set; }
        public long? Used { get; private set; }
        public long? Free { get; private set; }
        public bool HasAny { get { return Total.HasValue || Used.HasValue || Free.HasValue; } }
        public bool HasRatio { get { return Total.HasValue && Total.Value > 0 && Used.HasValue && Used.Value <= Total.Value; } }
        public double Percent { get { return HasRatio ? Math.Min(100, Used.Value / (double)Total.Value * 100) : 0; } }
        private static long? NonNegative(Dictionary<string, object> data, string key)
        {
            object value; if (!data.TryGetValue(key, out value) || value == null) return null;
            long parsed;
            return long.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), out parsed) && parsed >= 0 ? (long?)parsed : null;
        }
        public static QuotaInfo Parse(Dictionary<string, object> data)
        {
            QuotaInfo q = new QuotaInfo { Total = NonNegative(data, "total"), Used = NonNegative(data, "used"), Free = NonNegative(data, "free") };
            if (q.Used.HasValue && q.Free.HasValue && q.Used.Value <= long.MaxValue - q.Free.Value)
                q.Total = q.Used.Value + q.Free.Value;
            if (q.Total.HasValue && ((q.Used.HasValue && q.Used.Value > q.Total.Value) || (q.Free.HasValue && q.Free.Value > q.Total.Value)))
                q.Total = null;
            return q;
        }
        public static string Format(long value)
        {
            string[] suffix = { "B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB" };
            double bytes = value; int i = 0;
            while (bytes >= 1024 && i < suffix.Length - 1) { bytes /= 1024; i++; }
            return bytes.ToString(i == 0 ? "0" : "0.#") + " " + suffix[i];
        }
        public string Describe()
        {
            if (!HasAny) return "服务器未提供容量";
            if (Free.HasValue && Total.HasValue) return "可用 " + Format(Free.Value) + " / " + Format(Total.Value);
            if (Free.HasValue) return "可用 " + Format(Free.Value) + " · 总量未知";
            if (Used.HasValue) return "已用 " + Format(Used.Value) + " · 总量未知";
            return "总量 " + Format(Total.Value) + " · 可用量未知";
        }
    }
}
