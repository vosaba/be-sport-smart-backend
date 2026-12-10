# Production image of the API: build with the .NET 8 SDK, run on the ASP.NET runtime.
# Used by vosaba/lockit-infra (./deploy.sh bss), which builds it on the server. Multi-arch: amd64 and arm64.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish bootstraps/Bss.Bootstrap/Bss.Bootstrap.csproj -c Release -o /app --nologo

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "Bss.Bootstrap.dll"]
