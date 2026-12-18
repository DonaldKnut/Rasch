# Builds either host: docker build -f deploy/docker/Dockerfile --build-arg PROJECT=Rasch.Api .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src

COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/ src/

RUN dotnet restore "src/Hosts/${PROJECT}/${PROJECT}.csproj"
RUN dotnet publish "src/Hosts/${PROJECT}/${PROJECT}.csproj" -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
ARG PROJECT
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    APP_DLL=${PROJECT}.dll

COPY --from=build /app .

USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\""]
