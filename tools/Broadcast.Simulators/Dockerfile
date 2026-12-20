# Stage 1: Build and publish .NET 10 Broadcast.Simulators console app
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY src/Broadcast.Core/Broadcast.Core.csproj src/Broadcast.Core/
COPY src/Broadcast.Contracts/Broadcast.Contracts.csproj src/Broadcast.Contracts/
COPY src/Broadcast.Protocols/Broadcast.Protocols.csproj src/Broadcast.Protocols/
COPY tools/Broadcast.Simulators/Broadcast.Simulators.csproj tools/Broadcast.Simulators/

RUN dotnet restore tools/Broadcast.Simulators/Broadcast.Simulators.csproj

COPY src/Broadcast.Core/ src/Broadcast.Core/
COPY src/Broadcast.Contracts/ src/Broadcast.Contracts/
COPY src/Broadcast.Protocols/ src/Broadcast.Protocols/
COPY tools/Broadcast.Simulators/ tools/Broadcast.Simulators/
COPY simulators/ simulators/

RUN dotnet publish tools/Broadcast.Simulators/Broadcast.Simulators.csproj -c Release -o /app/publish --no-restore

# Stage 2: Lightweight .NET 10 runtime image
FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app

COPY --from=build /app/publish ./

ENV SIMULATOR_BIND_ADDRESS=0.0.0.0

EXPOSE 9990 8910 8010 40001/tcp 40001/udp

ENTRYPOINT ["dotnet", "Broadcast.Simulators.dll"]
CMD ["--scenario", "/app/simulators/studio-a.json"]
