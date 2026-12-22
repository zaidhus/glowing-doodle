using System.Globalization;

internal static class Program
{
    private static readonly string[] Symbols =
        ["AAPL", "MSFT", "NVDA", "GOOGL", "AMZN", "META", "AVGO", "ORCL", "ADBE", "CRM"];

    private static async Task<int> Main()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("TechStocks/1.0");
        return await RunAsync(client, Console.Out, Console.Error, DateTime.UtcNow);
    }

    internal static async Task<int> RunAsync(HttpClient client, TextWriter output, TextWriter error, DateTime today)
    {
        var quotes = new List<StockPerformance>();
        var start = today.AddDays(-45).ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        foreach (var symbol in Symbols)
        {
            try
            {
                var csv = await client.GetStringAsync(
                    $"https://stooq.com/q/d/l/?s={symbol.ToLowerInvariant()}.us&i=d&d1={start}");
                quotes.Add(ParsePerformance(symbol, csv));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or FormatException or IOException)
            {
                await error.WriteLineAsync($"Unable to retrieve daily prices for {symbol}: {ex.Message}");
                return 1;
            }
        }

        var latest = quotes[0];
        if (quotes.Any(q => q.Date != latest.Date || q.PreviousDate != latest.PreviousDate))
        {
            await error.WriteLineAsync("Stock prices do not cover the same two trading dates; no ranking was produced.");
            return 1;
        }

        await output.WriteLineAsync($"Top five tech watchlist stocks for {latest.Date:yyyy-MM-dd} (vs {latest.PreviousDate:yyyy-MM-dd})");
        await output.WriteLineAsync("Symbol    Close (USD)    Change");
        foreach (var quote in quotes.OrderByDescending(q => q.ChangePercent).ThenBy(q => q.Symbol, StringComparer.Ordinal).Take(5))
        {
            await output.WriteLineAsync(FormattableString.Invariant(
                $"{quote.Symbol,-8}  {quote.Close,11:F2}  {quote.ChangePercent,8:F2}%"));
        }
        return 0;
    }

    private static StockPerformance ParsePerformance(string symbol, string csv)
    {
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 3 || lines[0].TrimStart('\uFEFF') != "Date,Open,High,Low,Close,Volume")
            throw new FormatException("Expected at least two daily prices in Stooq CSV format.");

        var prices = new List<(DateOnly Date, decimal Close)>();
        foreach (var line in lines.Skip(1))
        {
            var fields = line.Split(',');
            if (fields.Length != 6 ||
                !DateOnly.TryParseExact(fields[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                !decimal.TryParse(fields[4], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var close) ||
                close <= 0)
                throw new FormatException("Invalid daily price data.");
            prices.Add((date, close));
        }

        var recent = prices.OrderByDescending(p => p.Date).Take(2).ToArray();
        if (recent.Length < 2 || recent[0].Date == recent[1].Date)
            throw new FormatException("Expected prices for two distinct trading dates.");

        return new StockPerformance(symbol, recent[0].Date, recent[1].Date, recent[0].Close,
            (recent[0].Close - recent[1].Close) / recent[1].Close * 100);
    }

    private sealed record StockPerformance(string Symbol, DateOnly Date, DateOnly PreviousDate, decimal Close, decimal ChangePercent);
}
