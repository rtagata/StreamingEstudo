using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;

namespace StreamingEstudo;

// ============================================================
// PASSO 1 - STREAMING NO CONSOLE
// O modelo devolve a resposta pedaco a pedaco conforme gera,
// e a tela mostra digitando. A metrica que importa e o tempo
// ate o primeiro pedaco: e ele que decide se o usuario sente
// o sistema vivo ou travado.
// ============================================================
public static class Passo1Streaming
{
    // Pergunta ao modelo em streaming e imprime cada pedaco com o tempo.
    public static async Task ExecutarAsync(HttpClient http)
    {
        Console.WriteLine("=== Passo 1: streaming no console ===");
        Console.WriteLine();

        var pergunta = "explique em um paragrafo como funciona um fundo de investimento";
        Console.WriteLine($"Pergunta: {pergunta}");
        Console.WriteLine();

        var corpo = new
        {
            model = "phi3:mini",
            stream = true,
            options = new { temperature = 0.2 },
            messages = new[]
            {
                new { role = "system", content = "Responda em portugues brasileiro, direto." },
                new { role = "user", content = pergunta }
            }
        };

        var cronometro = Stopwatch.StartNew();

        using var requisicao = new HttpRequestMessage(
            HttpMethod.Post, "http://localhost:11434/api/chat")
        {
            Content = JsonContent.Create(corpo)
        };

        using var resposta = await http.SendAsync(
            requisicao, HttpCompletionOption.ResponseHeadersRead);
        resposta.EnsureSuccessStatusCode();

        using var fluxo = await resposta.Content.ReadAsStreamAsync();
        using var leitor = new StreamReader(fluxo);

        var pedacos = 0;
        long tempoPrimeiroPedaco = 0;
        var textoCompleto = new System.Text.StringBuilder();

        string? linha;
        while ((linha = await leitor.ReadLineAsync()) != null)
        {
            if (string.IsNullOrWhiteSpace(linha)) continue;

            using var json = JsonDocument.Parse(linha);
            var pedaco = json.RootElement
                .GetProperty("message")
                .GetProperty("content")
                .GetString() ?? "";

            if (pedaco.Length == 0) continue;

            pedacos++;
            if (pedacos == 1) tempoPrimeiroPedaco = cronometro.ElapsedMilliseconds;
            textoCompleto.Append(pedaco);

            Console.WriteLine($"  [{cronometro.ElapsedMilliseconds,6} ms] pedaco {pedacos}: \"{pedaco}\"");
        }

        cronometro.Stop();
        Console.WriteLine();
        Console.WriteLine($"Tempo ate o primeiro pedaco: {tempoPrimeiroPedaco} ms");
        Console.WriteLine($"Tempo total: {cronometro.ElapsedMilliseconds} ms em {pedacos} pedacos");
        Console.WriteLine();
        Console.WriteLine("Resposta montada:");
        Console.WriteLine(textoCompleto.ToString().Trim());
        Console.WriteLine();
        Console.WriteLine("Sem streaming, o usuario esperaria o tempo total olhando para a tela parada.");
        Console.WriteLine("Com streaming, ele comeca a ler no primeiro pedaco.");
    }
}