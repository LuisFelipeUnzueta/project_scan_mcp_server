# syntax=docker/dockerfile:1

# ---- build/publish ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy only project files first (better layer caching)
COPY ServidorMcp.slnx ./
COPY ServidorMcp.Server/ServidorMcp.Server.csproj ServidorMcp.Server/

RUN dotnet restore ServidorMcp.Server/ServidorMcp.Server.csproj

# Copy the rest
COPY . ./

RUN dotnet publish ServidorMcp.Server/ServidorMcp.Server.csproj -c Release -o /app/publish --no-restore

# ---- runtime ----
FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app

# MCP stdio: manter stdout/stderr; o cliente é quem fala JSON-RPC
COPY --from=build /app/publish ./

ENTRYPOINT ["dotnet", "ServidorMcp.Server.dll"]
