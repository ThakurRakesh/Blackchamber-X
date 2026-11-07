# ==============================================================================
# Custom LLM Studio (ZARQEV TECHNOLOGIES) - Containerfile
# Multi-stage production build targeting .NET 10.0 runtime
# ==============================================================================

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files for caching package restore
COPY ["CustomLLMStudio.slnx", "./"]
COPY ["src/CustomLLMStudio.Domain/CustomLLMStudio.Domain.csproj", "src/CustomLLMStudio.Domain/"]
COPY ["src/CustomLLMStudio.Application/CustomLLMStudio.Application.csproj", "src/CustomLLMStudio.Application/"]
COPY ["src/CustomLLMStudio.Infrastructure/CustomLLMStudio.Infrastructure.csproj", "src/CustomLLMStudio.Infrastructure/"]
COPY ["src/CustomLLMStudio.Api/CustomLLMStudio.Api.csproj", "src/CustomLLMStudio.Api/"]
COPY ["src/CustomLLMStudio.Cli/CustomLLMStudio.Cli.csproj", "src/CustomLLMStudio.Cli/"]
COPY ["tests/CustomLLMStudio.Tests/CustomLLMStudio.Tests.csproj", "tests/CustomLLMStudio.Tests/"]

RUN dotnet restore src/CustomLLMStudio.Api/CustomLLMStudio.Api.csproj

# Copy source code and build
COPY . .
RUN dotnet publish src/CustomLLMStudio.Api/CustomLLMStudio.Api.csproj -c Release -o /app/publish /p:UseAppHost=false

# ==============================================================================
# Production Runtime
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Offline media engines: espeak-ng (text-to-speech fallback) and ffmpeg (audio/video conversion for whisper.cpp)
RUN apt-get update && apt-get install -y --no-install-recommends espeak-ng ffmpeg && rm -rf /var/lib/apt/lists/*

# Harden security: create non-root service account
RUN groupadd -g 10001 studio && \
    useradd -u 10001 -g studio -s /bin/false -m studio

# Setup data directory with appropriate permissions
RUN mkdir -p /app/data && chown -R studio:studio /app

COPY --from=build --chown=studio:studio /app/publish .

USER studio:studio

ENV ASPNETCORE_URLS=http://+:5000 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    Studio__DataDirectory=/app/data \
    Studio__Egress__AirGapped=true

EXPOSE 5000

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
  CMD curl -f http://localhost:5000/studio/about || exit 1

ENTRYPOINT ["dotnet", "CustomLLMStudio.Api.dll"]
