using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using projetomusica.models;

namespace projetomusica.services
{
    public interface IMountebankService
    {
        Task<bool> ValidarCompraExterna(string concerto, decimal valor);
    }

    public class MountebankService : IMountebankService
    {
        private readonly HttpClient _http;

        public MountebankService(HttpClient http, IConfiguration configuration)
        {
            _http = http;
            // Busca a URL do Mountebank do appsettings ou variáveis de ambiente (Docker)
            // Se não encontrar, usa o localhost padrão
            var mbUrl = configuration["Mountebank:Url"] ?? "http://localhost:8000";
            _http.BaseAddress = new Uri(mbUrl);
        }

        public async Task<bool> ValidarCompraExterna(string concerto, decimal valor)
        {
            try 
            {
                var payload = new { concerto = concerto, valor = valor, timestamp = DateTime.Now };
                var json = JsonSerializer.Serialize(payload);
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                
                var res = await _http.PostAsync("/bilhetes", content);
                return res.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        }
    }
}
