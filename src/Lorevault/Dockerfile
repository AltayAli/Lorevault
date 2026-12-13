# Build context: repo root  ->  docker build -f src/Lorevault/Dockerfile .

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
# Data Protection key ring (compose volume mounts here; a fresh named volume inherits this ownership).
RUN mkdir -p /var/lib/lorevault/dp-keys && chown $APP_UID /var/lib/lorevault/dp-keys
USER $APP_UID
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /source
COPY ["global.json", "Directory.Build.props", "Directory.Packages.props", ".editorconfig", "./"]
COPY ["src/Lorevault/Lorevault.csproj", "src/Lorevault/"]
RUN dotnet restore "src/Lorevault/Lorevault.csproj"
COPY src/Lorevault/ src/Lorevault/
WORKDIR /source/src/Lorevault
RUN dotnet build "Lorevault.csproj" -c $BUILD_CONFIGURATION -o /app/build --no-restore

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "Lorevault.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false --no-restore

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Lorevault.dll"]
