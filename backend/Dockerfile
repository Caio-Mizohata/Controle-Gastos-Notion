FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
COPY Directory.Build.targets ./
COPY src/ControleGastos.Api/ControleGastos.Api.csproj src/ControleGastos.Api/
RUN dotnet restore src/ControleGastos.Api/ControleGastos.Api.csproj
COPY src/ src/
RUN dotnet publish src/ControleGastos.Api/ControleGastos.Api.csproj -c Release --no-restore -o /app
# O volume novo herda o dono desta pasta; sem isso, a API não conseguiria gravar as chaves.
RUN mkdir /keys && chmod 700 /keys

# Não usar a variante "chiseled": ela não tem ICU, e a comparação sem acentos depende dele.
FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app ./
COPY --from=build --chown=app:app /keys /keys
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DataProtection__KeysPath=/keys \
    DOTNET_EnableDiagnostics=0
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "ControleGastos.Api.dll"]
