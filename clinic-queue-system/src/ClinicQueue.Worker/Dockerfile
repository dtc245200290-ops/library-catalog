FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ClinicQueue.Shared/ClinicQueue.Shared.csproj src/ClinicQueue.Shared/
COPY src/ClinicQueue.Worker/ClinicQueue.Worker.csproj src/ClinicQueue.Worker/
RUN dotnet restore src/ClinicQueue.Worker/ClinicQueue.Worker.csproj
COPY src/ src/
RUN dotnet publish src/ClinicQueue.Worker/ClinicQueue.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ClinicQueue.Worker.dll"]
