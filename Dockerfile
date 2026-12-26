# ==============================================================================
# Blackchamber-X - Containerfile
# Multi-stage production build targeting .NET 10.0 runtime
# ==============================================================================

# ---- in-house C++ engine (bcxcore): GGUF runner, quantizer, kernels, token saver, search
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS native
RUN apt-get update && apt-get install -y --no-install-recommends cmake g++ make && rm -rf /var/lib/apt/lists/*
COPY native/bcx_core /native
RUN cmake -S /native -B /native/build -DCMAKE_BUILD_TYPE=Release \
 && cmake --build /native/build -j \
 && cd /native/build && ./bcxcore_selftest

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy project files for caching package restore
COPY ["BlackchamberX.slnx", "./"]
COPY ["src/BlackchamberX.Domain/BlackchamberX.Domain.csproj", "src/BlackchamberX.Domain/"]
COPY ["src/BlackchamberX.Application/BlackchamberX.Application.csproj", "src/BlackchamberX.Application/"]
COPY ["src/BlackchamberX.Infrastructure/BlackchamberX.Infrastructure.csproj", "src/BlackchamberX.Infrastructure/"]
COPY ["src/BlackchamberX.Api/BlackchamberX.Api.csproj", "src/BlackchamberX.Api/"]
COPY ["src/BlackchamberX.Cli/BlackchamberX.Cli.csproj", "src/BlackchamberX.Cli/"]
COPY ["tests/BlackchamberX.Tests/BlackchamberX.Tests.csproj", "tests/BlackchamberX.Tests/"]

RUN dotnet restore src/BlackchamberX.Api/BlackchamberX.Api.csproj

# Copy source code and build
COPY . .
RUN dotnet publish src/BlackchamberX.Api/BlackchamberX.Api.csproj -c Release -o /app/publish /p:UseAppHost=false /p:BcxSkipNative=true

# ==============================================================================
# Production Runtime
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Offline media engines: espeak-ng (text-to-speech fallback) and ffmpeg (audio/video conversion for whisper.cpp)
# Optional: headless Chromium for the browser agent (adds ~300 MB): docker build --build-arg INSTALL_CHROMIUM=true .
ARG INSTALL_CHROMIUM=false
RUN apt-get update && apt-get install -y --no-install-recommends espeak-ng ffmpeg curl \
 && if [ "$INSTALL_CHROMIUM" = "true" ]; then apt-get install -y --no-install-recommends chromium; fi \
 && rm -rf /var/lib/apt/lists/*

# Harden security: create non-root service account
RUN groupadd -g 10001 studio && \
    useradd -u 10001 -g studio -s /bin/false -m studio

# Setup data directory with appropriate permissions
RUN mkdir -p /app/data && chown -R studio:studio /app

COPY --from=build --chown=studio:studio /app/publish .
COPY --from=native --chown=studio:studio /native/build/libbcxcore.so /app/libbcxcore.so

USER studio:studio

ENV ASPNETCORE_URLS=http://+:5000 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    Studio__DataDirectory=/app/data \
    Studio__Egress__AirGapped=true \
    BCX_NATIVE_DIR=/app \
    BCX_CHROME=/usr/bin/chromium

EXPOSE 5000

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
  CMD curl -f http://localhost:5000/studio/about || exit 1

ENTRYPOINT ["dotnet", "BlackchamberX.Api.dll"]
