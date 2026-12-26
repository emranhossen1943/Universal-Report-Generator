namespace Phase0;

// All data here is invented. No names, figures or layouts come from a real system.

public sealed record Candidate(string Roll, string Name, string Programme, string Centre, string Hall, int Seat,
    IReadOnlyList<(DateOnly Date, string Time, string Paper)> Schedule);

public sealed record SalesRow(string Region, string Code, string Product, string Pack, int TargetQty, int SalesQty,
    decimal TargetValue, decimal SalesValue)
{
    public decimal Achievement => TargetValue == 0 ? 0 : SalesValue / TargetValue * 100m;
}

public sealed record AttendanceRow(string EmployeeId, string Name, string Territory, IReadOnlyDictionary<DateOnly, string> Days);

public static class SampleData
{
    static readonly string[] First = ["Arif", "Nusrat", "Tanvir", "Farhana", "Imran", "Sadia", "Rakib", "Mitu", "Hasan", "Jannat", "Sabbir", "Lamia", "Naim", "Tania", "Zahid", "Rima"];
    static readonly string[] Last = ["Rahman", "Akter", "Hossain", "Islam", "Chowdhury", "Karim", "Sarker", "Ahmed", "Khan", "Begum", "Uddin", "Mahmud"];
    static readonly string[] Regions = ["Central", "Northern", "Southern", "Eastern", "Western", "Coastal", "Hill Tracts", "Metro"];
    static readonly string[] Forms = ["Tablet", "Capsule", "Syrup", "Injection", "Cream", "Drops"];
    static readonly string[] Stems = ["Acta", "Beno", "Cardo", "Dermo", "Ento", "Flexa", "Gastro", "Hepa", "Immu", "Keto", "Lipo", "Neuro", "Opti", "Pulmo", "Reno", "Vita"];

    public static string PersonName(Random r) => $"{First[r.Next(First.Length)]} {Last[r.Next(Last.Length)]}";

    public static List<Candidate> Candidates(int count, int seed = 11)
    {
        var r = new Random(seed);
        var start = new DateOnly(2027, 1, 12);
        return Enumerable.Range(1, count).Select(i => new Candidate(
            Roll: $"R-{2027000 + i}",
            Name: PersonName(r),
            Programme: i % 3 == 0 ? "Part II Examination" : "Part I Examination",
            Centre: $"Examination Centre {1 + r.Next(6)}",
            Hall: $"Hall {(char)('A' + r.Next(5))}",
            Seat: 1 + r.Next(240),
            Schedule: [
                (start, "10:00 to 13:00", "Paper I: Basic Sciences"),
                (start.AddDays(2), "10:00 to 13:00", "Paper II: Clinical Practice"),
                (start.AddDays(5), "09:30 to 12:30", "Paper III: Structured Assessment")
            ])).ToList();
    }

    public static List<SalesRow> Sales(int count, int seed = 23)
    {
        var r = new Random(seed);
        var rows = new List<SalesRow>(count);
        for (int i = 0; i < count; i++)
        {
            var region = Regions[i * Regions.Length / count];
            var stem = Stems[r.Next(Stems.Length)];
            var form = Forms[r.Next(Forms.Length)];
            int strength = new[] { 5, 10, 20, 50, 100, 250, 500 }[r.Next(7)];
            int target = 200 + r.Next(4800);
            int sales = (int)(target * (0.55 + r.NextDouble() * 0.7));
            decimal price = Math.Round((decimal)(18 + r.NextDouble() * 640), 2);
            rows.Add(new SalesRow(region, $"P{1000 + i}", $"{stem}{(char)('a' + r.Next(26))}x {strength} mg {form}",
                form is "Syrup" or "Drops" ? "100 ml" : $"{10 * (1 + r.Next(3))}'s", target, sales, target * price, sales * price));
        }
        return rows;
    }

    public static (List<DateOnly> Days, List<AttendanceRow> Rows) Attendance(int employees, int year = 2026, int month = 12, int seed = 37)
    {
        var r = new Random(seed);
        var days = Enumerable.Range(1, DateTime.DaysInMonth(year, month)).Select(d => new DateOnly(year, month, d)).ToList();
        var rows = Enumerable.Range(1, employees).Select(i =>
        {
            var map = new Dictionary<DateOnly, string>();
            foreach (var d in days)
            {
                if (d.DayOfWeek == DayOfWeek.Friday) { map[d] = "H"; continue; }
                double roll = r.NextDouble();
                map[d] = roll < 0.86 ? "P" : roll < 0.94 ? "A" : "L";
            }
            return new AttendanceRow($"E{5000 + i}", PersonName(r), $"Territory {1 + (i - 1) / 12}", map);
        }).ToList();
        return (days, rows);
    }

    // Unicode Bengali with conjuncts and a reph, which need correct shaping.
    public const string BengaliUnicode = "শিক্ষার্থীর নাম, রেজিস্ট্রেশন নম্বর ও পরীক্ষার কেন্দ্র নিচে উল্লেখ করা হলো।";
    public const string BengaliUnicodeShort = "আমার সোনার বাংলা";
    // The same phrase typed for a legacy (ANSI, Bijoy-style) font: Latin code points that the font draws as Bengali.
    public const string BengaliLegacy = "Avgvi †mvbvi evsjv";

    public static readonly string[] WrapParagraphs =
    [
        "The candidate named above is admitted to the written examination and must report to the centre at least thirty minutes before the scheduled start of each paper.",
        "Sales value for the period was 1,284,560.75 against a target of 1,400,000.00, giving an achievement of 91.75% for the region and 88.20% for the territory.",
        "Please bring this admit card, a national identity document, two black ballpoint pens and a transparent water bottle; mobile telephones and smart watches are not permitted.",
        "Attendance is recorded day by day: P for present, A for absent, L for approved leave and H for a weekly holiday, with monthly totals shown at the end of each row.",
        "This agreement is made between the first party and the second party, hereinafter referred to jointly as the parties, and takes effect from the date of the last signature.",
        "Quarterly incentive is payable when cumulative achievement reaches 100% or more, calculated on invoiced value net of returns, discounts, bonuses and value added tax."
    ];

    public static readonly string[] WrapParagraphsBengali =
    [
        "উপরে উল্লিখিত প্রার্থীকে লিখিত পরীক্ষায় অংশগ্রহণের অনুমতি দেওয়া হলো এবং প্রতিটি পত্রের নির্ধারিত সময়ের অন্তত ত্রিশ মিনিট আগে কেন্দ্রে উপস্থিত থাকতে হবে।",
        "এই প্রতিবেদনে অঞ্চলভিত্তিক বিক্রয়, লক্ষ্যমাত্রা ও অর্জনের শতকরা হার দেখানো হয়েছে এবং প্রতিটি অঞ্চলের শেষে উপমোট উল্লেখ করা হয়েছে।",
        "দৈনিক উপস্থিতি প্রতিবেদনে প্রত্যেক কর্মকর্তার উপস্থিতি, অনুপস্থিতি ও ছুটির তথ্য তারিখ অনুযায়ী সাজানো থাকে।"
    ];
}
