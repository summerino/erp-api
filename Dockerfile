# One image recipe for both APIs: PROJECT=ERP.Web.API (back office, default) or PROJECT=ERP.Mobile.API (phone app).
ARG PROJECT=ERP.Web.API

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src
COPY . .
RUN dotnet publish $PROJECT/$PROJECT.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG PROJECT
ENV APP_DLL=$PROJECT.dll
# C# uses DateTime.Now and SQL uses Jakarta time (udf_current_local_time); business dates need both to agree.
ENV TZ=Asia/Jakarta
WORKDIR /app
COPY --from=build /app .
# The aspnet image listens on 8080; hosts that inject PORT (Render, Koyeb) map it via ASPNETCORE_HTTP_PORTS.
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\""]
