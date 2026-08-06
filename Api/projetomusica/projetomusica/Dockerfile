# Estágio de compilação
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["projetomusica.csproj", "./"]
RUN dotnet restore "projetomusica.csproj"
COPY . .
RUN dotnet publish "projetomusica.csproj" -c Release -o /app/publish

# Estágio final (imagem de execução)
FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "projetomusica.dll"]
