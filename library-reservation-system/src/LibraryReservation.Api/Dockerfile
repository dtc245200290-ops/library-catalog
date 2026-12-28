FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/LibraryReservation.Shared/LibraryReservation.Shared.csproj src/LibraryReservation.Shared/
COPY src/LibraryReservation.Api/LibraryReservation.Api.csproj src/LibraryReservation.Api/
RUN dotnet restore src/LibraryReservation.Api/LibraryReservation.Api.csproj
COPY src/ src/
RUN dotnet publish src/LibraryReservation.Api/LibraryReservation.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "LibraryReservation.Api.dll"]
