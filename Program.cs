using StreamingEstudo;

var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
await Passo1Streaming.ExecutarAsync(http);