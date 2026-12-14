using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VoiceDiary.Models;

namespace VoiceDiary.Services;

public record SearchResult(MemoryCard Card, string Excerpt, string[] Terms, SearchHit Hit);

public record SearchPeriod(DateTime? Start, DateTime? End, bool Latest, string Topic)
{
    public static SearchPeriod Parse(string query, DateTime today)
    {
        var text = TextNormalizer.NormalizeForSearch(query);
        foreach (var (en,fa) in new[] { ("last time","آخرین بار"), ("last week","هفته گذشته"),
            ("this week","این هفته"), ("last month","ماه گذشته"), ("this month","این ماه"),
            ("last year","پارسال"), ("this year","امسال"), ("today","امروز"), ("yesterday","دیروز") })
            text = System.Text.RegularExpressions.Regex.Replace(text,@"\b"+en+@"\b",fa);
        var latest = text.Contains("آخرین بار") || text.Contains("آخرین دفعه");
        text = text.Replace("آخرین بار","").Replace("آخرین دفعه","");
        var saturday = today.Date.AddDays(-((int)today.DayOfWeek + 1)%7);
        var calendar = new PersianCalendar();
        var year = calendar.ToDateTime(calendar.GetYear(today),1,1,0,0,0,0);
        var month = today.Date.AddDays(1-calendar.GetDayOfMonth(today));
        foreach (var (phrase,start,end) in new[]{
            ("هفته گذشته",saturday.AddDays(-7),saturday), ("هفته قبل",saturday.AddDays(-7),saturday),
            ("این هفته",saturday,saturday.AddDays(7)), ("پارسال",calendar.AddYears(year,-1),year),
            ("سال گذشته",calendar.AddYears(year,-1),year), ("امسال",year,calendar.AddYears(year,1)),
            ("ماه گذشته",calendar.AddMonths(month,-1),month), ("این ماه",month,calendar.AddMonths(month,1)),
            ("دیروز",today.Date.AddDays(-1),today.Date), ("امروز",today.Date,today.Date.AddDays(1))})
            if (text.Contains(phrase)) return new(start,end,latest,text.Replace(phrase,"").Trim());
        return new(null,null,latest,text.Trim());
    }
}

public sealed partial class TimelineStore
{
    public async Task<List<SearchResult>> FindAsync(SearchPeriod period, List<SearchHit> ranked, CancellationToken ct)
    {
        await _ready.Value;
        return await Task.Run(() =>
        {
            var terms = TextNormalizer.Tokenize(period.Topic).Where(t=>t is not ("رفتم" or "کردم" or "داشتم" or "بودم")).Take(16).ToArray();
            var scores = ranked.ToDictionary(h=>h.Key,h=>h.Score);
            using var db = Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                SELECT id,title,preview,weather,favorite,duration,tags,
                    CASE WHEN trim(markdown)='' THEN raw ELSE markdown END
                FROM memories JOIN transcripts USING(id)
                WHERE id >= $lo AND id < $hi AND id NOT IN (SELECT id FROM trash)
                ORDER BY id DESC
                """;
            cmd.Parameters.AddWithValue("$lo",period.Start?.ToString("yyyyMMdd",CultureInfo.InvariantCulture) ?? "");
            cmd.Parameters.AddWithValue("$hi",period.End?.ToString("yyyyMMdd",CultureInfo.InvariantCulture) ?? ":");
            using var rows = cmd.ExecuteReader();
            var best = new List<(int Count,SearchResult Item)>();
            while (rows.Read())
            {
                ct.ThrowIfCancellationRequested();
                var key = rows.GetString(0);
                var content = TextNormalizer.ToPlainText(rows.GetString(7));
                var normalized = TextNormalizer.NormalizeForSearch(content);
                var all = normalized + " " + TextNormalizer.NormalizeForSearch(rows.GetString(1)+" "+rows.GetString(6));
                var count = terms.Count(t=>all.Contains(t,StringComparison.Ordinal));
                var score = scores.GetValueOrDefault(key);
                if (count == 0 && score == 0 && (terms.Length > 0 || period.Start == null)) continue;
                var card = new MemoryCard(key,rows.GetString(1),rows.GetString(2),rows.GetString(3),rows.GetBoolean(4),
                    rows.GetString(5),rows.GetString(6),Entry(key));
                var center = terms.Select(t=>normalized.IndexOf(t,StringComparison.Ordinal)).Where(i=>i>=0)
                    .OrderByDescending(i=>terms.Count(t=>normalized.Substring(Math.Max(0,i-70),Math.Min(160,normalized.Length-Math.Max(0,i-70))).Contains(t)))
                    .FirstOrDefault();
                string Slice(int left,int length)
                {
                    var start = Math.Max(0,center-left);
                    var end = Math.Min(content.Length,start+length);
                    return (start>0?"…":"")+content[start..end]+(end<content.Length?"…":"");
                }
                var hit = new SearchHit(key,card.Entry.Timestamp,Slice(750,2000),score);
                best.Add((count,new(card,Slice(55,155).Replace('\n',' '),terms,hit)));
                if (best.Count > 10) best = Sort().Take(10).ToList();
            }
            IEnumerable<(int Count,SearchResult Item)> Sort() => period.Latest
                ? best.OrderByDescending(x=>x.Count).ThenByDescending(x=>x.Item.Hit.Timestamp)
                : best.OrderByDescending(x=>x.Count+40*x.Item.Hit.Score).ThenByDescending(x=>x.Item.Hit.Timestamp);
            return Sort().Select(x=>x.Item).ToList();
        },ct);
    }
}
