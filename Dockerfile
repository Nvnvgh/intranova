# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

ARG SERVICE_NAME
RUN test -n "$SERVICE_NAME"

COPY . .

RUN dotnet restore "src/${SERVICE_NAME}/${SERVICE_NAME}.csproj"

RUN dotnet publish "src/${SERVICE_NAME}/${SERVICE_NAME}.csproj" \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=8080

COPY --from=build /app/publish/ ./

EXPOSE 8080
USER $APP_UID

ENTRYPOINT ["dotnet", "\"$SERVICE_NAME.dll\""]
