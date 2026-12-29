FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app

COPY Directory.Build.props ./
COPY src/Library.Shared/Library.Shared.csproj src/Library.Shared/
COPY src/Library.Api/Library.Api.csproj src/Library.Api/
RUN dotnet restore src/Library.Api/Library.Api.csproj

COPY src/Library.Shared/ src/Library.Shared/
COPY src/Library.Api/ src/Library.Api/
RUN dotnet publish src/Library.Api/Library.Api.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

USER $APP_UID
COPY --from=build /out ./
ENTRYPOINT ["dotnet", "Library.Api.dll"]
