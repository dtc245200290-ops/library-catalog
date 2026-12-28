FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/ClinicQueue.Shared/ClinicQueue.Shared.csproj src/ClinicQueue.Shared/
COPY src/ClinicQueue.Notifications/ClinicQueue.Notifications.csproj src/ClinicQueue.Notifications/
RUN dotnet restore src/ClinicQueue.Notifications/ClinicQueue.Notifications.csproj
COPY src/ src/
RUN dotnet publish src/ClinicQueue.Notifications/ClinicQueue.Notifications.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ClinicQueue.Notifications.dll"]
