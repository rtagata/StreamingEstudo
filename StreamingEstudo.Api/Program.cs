using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;

// ============================================================
// PASSO 5 - DEPLOY EM DOCKER
// A API empacotada em imagem, subindo com um comando.
// Dentro do container ela escuta em 0.0.0.0, todas as
// interfaces, senao a porta publicada nao alcanca. O Ollama
// fica no hospedeiro, apontado pela configuracao do ambiente.
// ============================================================
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHttpClient("ollama", cliente =>
    cliente.Timeout = TimeSpan.FromMinutes(5));

var fila = Channel.CreateUnbounded<(string Id, string Pergunta)>();
var resultados = new ConcurrentDictionary<string, string>();
builder.Services.AddSingleton(fila);
builder.Services.AddSingleton(resultados);
builder.Services.AddHostedService<TrabalhadorFila>();

var app = builder.Build();

// Configuracao do LLM vinda do ambiente, nao do codigo.
var enderecoLlm = builder.Configuration["Llm:Endereco"] ?? "http://localhost:11434";
var modeloLlm = builder.Configuration["Llm:Modelo"] ?? "phi3:mini";

// Health check simples para saber se a API esta viva.
app.MapGet("/saude", () => Results.Ok("Healthy"));

// Mostra qual LLM esta configurado neste ambiente, sem segredo.
app.MapGet("/config", () => Results.Ok(new
{
    endereco = enderecoLlm,
    modelo = modeloLlm
}));

// Recebe a pergunta e devolve a resposta em fluxo SSE (Passo 2).
app.MapGet("/perguntar", async (
    string pergunta, HttpContext contexto, IHttpClientFactory fabrica) =>
{
    contexto.Response.Headers.ContentType = "text/event-stream";
    contexto.Response.Headers.CacheControl = "no-cache";

    var http = fabrica.CreateClient("ollama");
    var corpo = new
    {
        model = modeloLlm,
        stream = true,
        options = new { temperature = 0.2 },
        messages = new[]
        {
            new { role = "system", content = "Responda em portugues brasileiro, direto, em no maximo 3 linhas." },
            new { role = "user", content = pergunta }
        }
    };

    using var requisicao = new HttpRequestMessage(
        HttpMethod.Post, $"{enderecoLlm}/api/chat")
    {
        Content = JsonContent.Create(corpo)
    };

    using var resposta = await http.SendAsync(
        requisicao, HttpCompletionOption.ResponseHeadersRead);
    resposta.EnsureSuccessStatusCode();

    using var fluxo = await resposta.Content.ReadAsStreamAsync();
    using var leitor = new StreamReader(fluxo);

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

        await contexto.Response.WriteAsync($"data: {pedaco}\n\n");
        await contexto.Response.Body.FlushAsync();
    }

    await contexto.Response.WriteAsync("data: [FIM]\n\n");
    await contexto.Response.Body.FlushAsync();
});

// Recebe trabalho pesado, enfileira e devolve o protocolo na hora (Passo 3).
app.MapPost("/analisar", async (
    PedidoAnalise pedido,
    Channel<(string Id, string Pergunta)> filaTrabalho,
    ConcurrentDictionary<string, string> resultadosTrabalho) =>
{
    var id = Guid.NewGuid().ToString("N")[..8];
    resultadosTrabalho[id] = "processando";
    await filaTrabalho.Writer.WriteAsync((id, pedido.Pergunta));
    return Results.Accepted($"/resultado/{id}", new { id, status = "processando" });
});

// Consulta o resultado pelo protocolo.
app.MapGet("/resultado/{id}", (
    string id, ConcurrentDictionary<string, string> resultadosTrabalho) =>
{
    if (!resultadosTrabalho.TryGetValue(id, out var resultado))
        return Results.NotFound(new { id, status = "nao encontrado" });

    return Results.Ok(new { id, status = resultado == "processando" ? "processando" : "pronto", resultado });
});

app.Run("http://0.0.0.0:5200");

// Pedido de analise que entra na fila.
public record PedidoAnalise(string Pergunta);

// Worker que consome a fila e processa um pedido por vez.
public class TrabalhadorFila(
    Channel<(string Id, string Pergunta)> fila,
    ConcurrentDictionary<string, string> resultados,
    IHttpClientFactory fabrica,
    IConfiguration configuracao,
    ILogger<TrabalhadorFila> log) : BackgroundService
{
    private readonly string _enderecoLlm =
        configuracao["Llm:Endereco"] ?? "http://localhost:11434";
    private readonly string _modeloLlm =
        configuracao["Llm:Modelo"] ?? "phi3:mini";

    // Le a fila sem parar, processando cada pedido no modelo.
    protected override async Task ExecuteAsync(CancellationToken cancelamento)
    {
        await foreach (var (id, pergunta) in fila.Reader.ReadAllAsync(cancelamento))
        {
            log.LogInformation("Processando pedido {Id}: {Pergunta}", id, pergunta);

            var http = fabrica.CreateClient("ollama");
            var corpo = new
            {
                model = _modeloLlm,
                stream = false,
                options = new { temperature = 0.2 },
                messages = new[]
                {
                    new { role = "system", content = "Responda em portugues brasileiro, direto, em no maximo 3 linhas." },
                    new { role = "user", content = pergunta }
                }
            };

            var resposta = await http.PostAsJsonAsync(
                $"{_enderecoLlm}/api/chat", corpo, cancelamento);
            resposta.EnsureSuccessStatusCode();

            using var json = JsonDocument.Parse(
                await resposta.Content.ReadAsStringAsync(cancelamento));
            resultados[id] = json.RootElement
                .GetProperty("message")
                .GetProperty("content")
                .GetString()!.Trim();

            log.LogInformation("Pedido {Id} pronto", id);
        }
    }
}