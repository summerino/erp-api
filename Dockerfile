FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish ERP.Web.API/ERP.Web.API.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
# The aspnet image listens on 8080; hosts that inject PORT (Render, Koyeb) map it via ASPNETCORE_HTTP_PORTS.
EXPOSE 8080
ENTRYPOINT ["dotnet", "ERP.Web.API.dll"]
