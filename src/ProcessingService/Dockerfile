FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
EXPOSE 5002

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["src/ProcessingService/ProcessingService.csproj", "src/ProcessingService/"]
COPY ["shared/SharedModels/SharedModels.csproj", "shared/SharedModels/"]
RUN dotnet restore "src/ProcessingService/ProcessingService.csproj"
COPY . .
WORKDIR "/src/src/ProcessingService"
RUN dotnet build "ProcessingService.csproj" -c Release -o /app/build

FROM build AS publish
RUN dotnet publish "ProcessingService.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENV ASPNETCORE_URLS=http://+:5002
ENTRYPOINT ["dotnet", "ProcessingService.dll"]
