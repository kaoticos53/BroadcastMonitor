# Stage 1: Build React + TypeScript + Vite frontend
FROM node:22-alpine AS frontend-build
WORKDIR /src/web

COPY web/package.json web/package-lock.json ./
RUN npm ci

COPY web/ ./
RUN npm run build

# Stage 2: Build and publish .NET 10 backend API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS backend-build
WORKDIR /src

COPY src/Broadcast.Core/Broadcast.Core.csproj src/Broadcast.Core/
COPY src/Broadcast.Contracts/Broadcast.Contracts.csproj src/Broadcast.Contracts/
COPY src/Broadcast.Transports/Broadcast.Transports.csproj src/Broadcast.Transports/
COPY src/Broadcast.Protocols/Broadcast.Protocols.csproj src/Broadcast.Protocols/
COPY src/Broadcast.Drivers/Broadcast.Drivers.csproj src/Broadcast.Drivers/
COPY src/Broadcast.Infrastructure/Broadcast.Infrastructure.csproj src/Broadcast.Infrastructure/
COPY src/Broadcast.Api/Broadcast.Api.csproj src/Broadcast.Api/

RUN dotnet restore src/Broadcast.Api/Broadcast.Api.csproj

COPY src/ src/
COPY profiles/ profiles/

RUN dotnet publish src/Broadcast.Api/Broadcast.Api.csproj -c Release -o /app/publish --no-restore

# Stage 3: Lightweight ASP.NET Core runtime image
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

RUN mkdir -p /app/data /app/profiles

COPY --from=backend-build /app/publish ./
COPY --from=frontend-build /src/web/dist ./wwwroot

ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_URLS=http://+:8080
ENV ConnectionStrings__BroadcastDb="Data Source=/app/data/broadcast.db"
ENV Broadcast__ProfilesDirectory=/app/profiles

EXPOSE 8080

ENTRYPOINT ["dotnet", "Broadcast.Api.dll"]
