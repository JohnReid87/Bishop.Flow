# The sync server's image. Build from the repository root, since it needs src/Wafl.Words too:
#   docker build -f src/Wafl.Sync/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Wafl.Words/ src/Wafl.Words/
COPY src/Wafl.Sync/ src/Wafl.Sync/
RUN dotnet publish src/Wafl.Sync/Wafl.Sync.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
USER $APP_UID
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "Wafl.Sync.dll"]
