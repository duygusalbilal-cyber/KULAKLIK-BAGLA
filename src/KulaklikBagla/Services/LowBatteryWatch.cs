using System.Collections.Generic;

namespace KulaklikBagla.Services
{
    /// <summary>Pil eşiğin altına inince parça başına bir kez uyarır; şarj olunca veya pil toparlanınca yeniden kurulur.</summary>
    public sealed class LowBatteryWatch
    {
        private readonly HashSet<string> _warned = new HashSet<string>();

        public string Check(AirPodsBatteryService.Status s, int limit)
        {
            var low = new List<string>();
            Part("Sol", s.Left, s.LeftCharging);
            Part("Sağ", s.Right, s.RightCharging);
            Part("Kutu", s.Case, s.CaseCharging);
            return low.Count == 0 ? null : string.Join(", ", low);

            void Part(string name, int? level, bool charging)
            {
                if (level == null) return;
                if (charging || level >= limit + 10) { _warned.Remove(name); return; }
                if (level <= limit && _warned.Add(name)) low.Add(name + " %" + level);
            }
        }
    }
}
