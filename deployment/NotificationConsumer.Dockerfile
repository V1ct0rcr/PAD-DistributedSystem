FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/consumers/NotificationConsumer/NotificationConsumer.csproj
RUN dotnet publish src/consumers/NotificationConsumer/NotificationConsumer.csproj -c Release -o /app/publish --no-restore
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "NotificationConsumer.dll"]
