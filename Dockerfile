# Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Boligoen.slnx ./
COPY src/Boligoen.Client/Boligoen.Client.csproj src/Boligoen.Client/
COPY src/Boligoen.Web/Boligoen.Web.csproj src/Boligoen.Web/
RUN dotnet restore src/Boligoen.Web/Boligoen.Web.csproj
COPY src/ src/
RUN dotnet publish src/Boligoen.Web/Boligoen.Web.csproj -c Release -o /app --no-restore

# Run
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Boligoen.Web.dll"]
