FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /app

COPY Directory.Build.props ./
COPY src/Library.Client/Library.Client.csproj src/Library.Client/
RUN dotnet restore src/Library.Client/Library.Client.csproj

COPY src/Library.Client/ src/Library.Client/
RUN dotnet publish src/Library.Client/Library.Client.csproj -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

USER $APP_UID
COPY --from=build /out ./
ENTRYPOINT ["dotnet", "Library.Client.dll"]
