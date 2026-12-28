FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ClinicQueue.Shared/ClinicQueue.Shared.csproj src/ClinicQueue.Shared/
COPY src/ClinicQueue.Api/ClinicQueue.Api.csproj src/ClinicQueue.Api/
RUN dotnet restore src/ClinicQueue.Api/ClinicQueue.Api.csproj
COPY src/ src/
RUN dotnet publish src/ClinicQueue.Api/ClinicQueue.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ClinicQueue.Api.dll"]
