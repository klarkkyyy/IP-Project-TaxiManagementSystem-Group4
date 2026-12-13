# Builds and runs LARGA Dispatch on a host that uses Docker, such as Render.
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY LARGA.Dispatch/ LARGA.Dispatch/
RUN dotnet publish LARGA.Dispatch/LARGA.Dispatch.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:9.0
WORKDIR /app
COPY --from=build /app .
USER app
ENTRYPOINT ["dotnet", "LARGA.Dispatch.dll"]
