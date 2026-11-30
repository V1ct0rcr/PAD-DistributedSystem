FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/external-socket-service/ExternalSocketService/ExternalSocketService.csproj
RUN dotnet publish src/external-socket-service/ExternalSocketService/ExternalSocketService.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
EXPOSE 9000
ENTRYPOINT ["dotnet", "ExternalSocketService.dll"]
