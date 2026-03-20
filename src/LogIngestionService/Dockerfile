FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
EXPOSE 5001

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["src/LogIngestionService/LogIngestionService.csproj", "src/LogIngestionService/"]
COPY ["shared/SharedModels/SharedModels.csproj", "shared/SharedModels/"]
RUN dotnet restore "src/LogIngestionService/LogIngestionService.csproj"
COPY . .
WORKDIR "/src/src/LogIngestionService"
RUN dotnet build "LogIngestionService.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "LogIngestionService.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENV ASPNETCORE_URLS=http://+:5001
ENTRYPOINT ["dotnet", "LogIngestionService.dll"]
