# 1. La web
FROM node:22-alpine AS web
WORKDIR /repo/web
COPY web/package*.json ./
RUN npm ci
COPY web/ ./
RUN npm run build -- --outDir /wwwroot

# 2. El motor y la API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /repo
COPY Directory.Build.props ./
COPY src/MotorTurnos/MotorTurnos.csproj src/MotorTurnos/
COPY src/SaludSync/SaludSync.csproj src/SaludSync/
RUN dotnet restore src/SaludSync
COPY src/ src/
RUN dotnet publish src/SaludSync --no-restore -c Release -o /app

# 3. Solo lo necesario para ejecutar, con un usuario sin privilegios
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /wwwroot ./wwwroot
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "SaludSync.dll"]
