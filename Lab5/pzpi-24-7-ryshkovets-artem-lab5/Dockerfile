FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY RoboStand.Api/RoboStand.Api.csproj RoboStand.Api/
COPY RoboStand.Core/RoboStand.Core.csproj RoboStand.Core/
COPY RoboStand.Infrastructure/RoboStand.Infrastructure.csproj RoboStand.Infrastructure/
RUN dotnet restore RoboStand.Api/RoboStand.Api.csproj
COPY RoboStand.Api/ RoboStand.Api/
COPY RoboStand.Core/ RoboStand.Core/
COPY RoboStand.Infrastructure/ RoboStand.Infrastructure/
RUN dotnet publish RoboStand.Api/RoboStand.Api.csproj -c Release -o /out --no-restore /p:UseAppHost=false
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "RoboStand.Api.dll"]
