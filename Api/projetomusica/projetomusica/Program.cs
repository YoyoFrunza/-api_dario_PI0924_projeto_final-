using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Polly;
using projetomusica.services;
using projetomusica.models;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.OpenApi.Models;
using System;
using System.Collections.Generic;
using System.Linq;

var builder = WebApplication.CreateBuilder(args);

// --- CONFIGURAÇÃO DE RESILIÊNCIA (POLLY) ---
builder.Services.AddHttpClient<IMountebankService, MountebankService>()
    .AddTransientHttpErrorPolicy(p => p.WaitAndRetryAsync(3, _ => TimeSpan.FromSeconds(2)))
    .AddTransientHttpErrorPolicy(p => p.CircuitBreakerAsync(5, TimeSpan.FromSeconds(30)));

// --- CACHE LOCAL EM MEMÓRIA (POLLY-STYLE CACHE HÍBRIDO) ---
builder.Services.AddMemoryCache();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// --- CONFIGURAÇÃO DO SWAGGER COM JWT ---
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { 
        Title = "Sistema de Gestão de Concertos Dinâmico", 
        Version = "v1",
        Description = "API Completa: Cria concertos, gere stock e compra bilhetes com resiliência Polly."
    });

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Description = "Insira o token JWT desta forma: Bearer {seu_token}",
        Name = "Authorization",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.ApiKey,
        Scheme = "Bearer"
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            new string[] {}
        }
    });
});

// --- CONFIGURAÇÃO DE SEGURANÇA JWT ---
var key = Encoding.ASCII.GetBytes("chave_secreta_da_nossa_banda_123456789");
builder.Services.AddAuthentication(x => {
    x.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    x.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
}).AddJwtBearer(x => {
    x.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(key),
        ValidateIssuer = false,
        ValidateAudience = false
    };
});

builder.Services.AddAuthorization();
var app = builder.Build();

// --- BASE DE DADOS EM MEMÓRIA (LISTA ESTÁTICA) ---
var baseDadosConcertos = new List<ConcertoInfo>
{
    new ConcertoInfo { Nome = "Rock in Rio", BilhetesDisponiveis = 100, Preco = 80.0m },
    new ConcertoInfo { Nome = "Coldplay", BilhetesDisponiveis = 50, Preco = 120.0m }
};

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

// --- ENDPOINTS DA API ---

const string CACHE_KEY_LISTA = "concertos:lista";

// 1. LISTAR TODOS OS CONCERTOS (cache local de 15s)
app.MapGet("/api/concertos", (IMemoryCache cache) => {
    var lista = cache.GetOrCreate(CACHE_KEY_LISTA, entry => {
        entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(15);
        return baseDadosConcertos;
    });
    return Results.Ok(lista);
}).RequireAuthorization();

// 2. CRIAR NOVO CONCERTO (Aqui podes adicionar os concertos que quiseres!)
app.MapPost("/api/concertos", (ConcertoInfo novoConcerto, IMemoryCache cache) => {
    if (baseDadosConcertos.Any(c => c.Nome.Equals(novoConcerto.Nome, StringComparison.OrdinalIgnoreCase)))
    {
        return Results.BadRequest(new { mensagem = "Este concerto já existe!" });
    }
    baseDadosConcertos.Add(novoConcerto);
    cache.Remove(CACHE_KEY_LISTA);
    return Results.Created($"/api/concertos/{novoConcerto.Nome}", novoConcerto);
}).RequireAuthorization();

// 3. CONSULTAR UM CONCERTO POR NOME
app.MapGet("/api/concertos/{nome}", (string nome) => {
    var concerto = baseDadosConcertos.FirstOrDefault(c => c.Nome.Equals(nome, StringComparison.OrdinalIgnoreCase));
    return concerto != null ? Results.Ok(concerto) : Results.NotFound(new { erro = "Concerto não encontrado" });
}).RequireAuthorization();

// 3b. ATUALIZAR STOCK/PREÇO DE UM CONCERTO
app.MapPut("/api/concertos/{nome}", (string nome, ConcertoInfo dados, IMemoryCache cache) => {
    var concerto = baseDadosConcertos.FirstOrDefault(c => c.Nome.Equals(nome, StringComparison.OrdinalIgnoreCase));
    if (concerto == null) return Results.NotFound(new { erro = "Concerto não encontrado" });

    concerto.BilhetesDisponiveis = dados.BilhetesDisponiveis;
    concerto.Preco = dados.Preco;
    cache.Remove(CACHE_KEY_LISTA);
    return Results.Ok(concerto);
}).RequireAuthorization();

// 3c. REMOVER UM CONCERTO
app.MapDelete("/api/concertos/{nome}", (string nome, IMemoryCache cache) => {
    var concerto = baseDadosConcertos.FirstOrDefault(c => c.Nome.Equals(nome, StringComparison.OrdinalIgnoreCase));
    if (concerto == null) return Results.NotFound(new { erro = "Concerto não encontrado" });

    baseDadosConcertos.Remove(concerto);
    cache.Remove(CACHE_KEY_LISTA);
    return Results.NoContent();
}).RequireAuthorization();

// 4. COMPRAR BILHETES (Com atualização de stock e chamada ao Mountebank)
app.MapPost("/api/bilhetes/comprar", async (BilheteRequest req, IMountebankService svc, IMemoryCache cache) => {
    var concerto = baseDadosConcertos.FirstOrDefault(c => c.Nome.Equals(req.NomeConcerto, StringComparison.OrdinalIgnoreCase));
    
    if (concerto == null) return Results.NotFound(new { erro = "Concerto não existe no sistema." });
    
    if (concerto.BilhetesDisponiveis < req.Quantidade) 
        return Results.BadRequest(new { erro = $"Stock insuficiente. Apenas restam {concerto.BilhetesDisponiveis} bilhetes." });

    decimal valorTotal = concerto.Preco * req.Quantidade;

    // CHAMADA AO SERVIÇO EXTERNO (Mountebank + Polly)
    bool validacaoExterna = await svc.ValidarCompraExterna(concerto.Nome, valorTotal);

    if (!validacaoExterna)
        return Results.Problem("O serviço externo de pagamentos falhou. Tente novamente.");

    // ATUALIZAÇÃO DO STOCK EM MEMÓRIA
    concerto.BilhetesDisponiveis -= req.Quantidade;
    cache.Remove(CACHE_KEY_LISTA);

    return Results.Ok(new BilheteResponse {
        Id = "TKT-" + Guid.NewGuid().ToString().Substring(0, 8).ToUpper(),
        Status = $"Compra efetuada com sucesso para {concerto.Nome}!",
        ValorTotal = valorTotal
    });
}).RequireAuthorization();

app.Run();
