using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace FinancialControl.E2E;

/// <summary>
/// Segura as requisições que casam com o padrão até <see cref="LiberarAsync"/>: simula uma resposta atrasada sem
/// espera fixa. Ao liberar, cada requisição segurada segue para a API; se a tela já a cancelou, nada chega.
/// <see cref="LiberarAsync"/> só termina quando todas as seguradas terminaram no navegador (resposta recebida ou
/// requisição cancelada) e a tela teve a chance de aplicar (ou descartar) o que chegou.
/// </summary>
public sealed class RotaSegurada
{
    private readonly IPage _page;
    private readonly string _metodo;
    private readonly object _trava = new();
    private readonly TaskCompletionSource _liberar = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<IRequest> _primeira = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<IRequest, TaskCompletionSource> _seguradas = [];

    private RotaSegurada(IPage page, string metodo)
    {
        _page = page;
        _metodo = metodo;
    }

    /// <summary>Primeira requisição segurada: a tela já disparou a busca (e está esperando a resposta).</summary>
    public Task<IRequest> Chegou => _primeira.Task;

    /// <summary>Quantas requisições foram seguradas até agora.</summary>
    public int Quantidade { get { lock (_trava) return _seguradas.Count; } }

    public static async Task<RotaSegurada> SegurarAsync(IPage page, Regex url, string metodo = "GET")
    {
        var rota = new RotaSegurada(page, metodo);
        page.RequestFinished += (_, r) => rota.Terminou(r);
        page.RequestFailed += (_, r) => rota.Terminou(r);
        await page.RouteAsync(url, rota.TratarAsync);
        return rota;
    }

    private async Task TratarAsync(IRoute rota)
    {
        if (rota.Request.Method != _metodo || _liberar.Task.IsCompleted)
        {
            await rota.FallbackAsync();
            return;
        }
        lock (_trava) _seguradas.TryAdd(rota.Request, new(TaskCreationOptions.RunContinuationsAsynchronously));
        _primeira.TrySetResult(rota.Request);

        await _liberar.Task;
        try
        {
            await rota.ContinueAsync();
        }
        catch (PlaywrightException)
        {
            // A tela cancelou a requisição enquanto estava segurada: não há resposta para entregar.
            Terminou(rota.Request);
        }
    }

    private void Terminou(IRequest requisicao)
    {
        lock (_trava)
            if (_seguradas.TryGetValue(requisicao, out var fim)) fim.TrySetResult();
    }

    /// <summary>Solta as requisições seguradas e espera todas terminarem no navegador.</summary>
    public async Task LiberarAsync()
    {
        _liberar.TrySetResult();
        Task[] fins;
        lock (_trava) fins = _seguradas.Values.Select(f => f.Task).ToArray();
        await Task.WhenAll(fins).WaitAsync(TimeSpan.FromSeconds(15));
        // Dois quadros de animação: tempo para o React aplicar (ou descartar) uma resposta que tenha chegado.
        await _page.EvaluateAsync("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))");
    }
}
