FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/LibraryReservation.Shared/LibraryReservation.Shared.csproj src/LibraryReservation.Shared/
COPY src/LibraryReservation.Worker/LibraryReservation.Worker.csproj src/LibraryReservation.Worker/
RUN dotnet restore src/LibraryReservation.Worker/LibraryReservation.Worker.csproj
COPY src/ src/
RUN dotnet publish src/LibraryReservation.Worker/LibraryReservation.Worker.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "LibraryReservation.Worker.dll"]
