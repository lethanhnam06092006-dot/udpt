FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app

COPY Directory.Build.props ./
COPY src/Library.Shared/Library.Shared.csproj src/Library.Shared/
COPY src/Library.Worker/Library.Worker.csproj src/Library.Worker/
RUN dotnet restore src/Library.Worker/Library.Worker.csproj

COPY src/Library.Shared/ src/Library.Shared/
COPY src/Library.Worker/ src/Library.Worker/
RUN dotnet publish src/Library.Worker/Library.Worker.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app

USER $APP_UID
COPY --from=build /out ./
ENTRYPOINT ["dotnet", "Library.Worker.dll"]
