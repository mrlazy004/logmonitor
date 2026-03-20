FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["src/BlazorDashboard/BlazorDashboard.csproj", "src/BlazorDashboard/"]
COPY ["shared/SharedModels/SharedModels.csproj", "shared/SharedModels/"]
RUN dotnet restore "src/BlazorDashboard/BlazorDashboard.csproj"
COPY . .
WORKDIR "/src/src/BlazorDashboard"
RUN dotnet publish "BlazorDashboard.csproj" -c Release -o /app/publish /p:UseAppHost=false

FROM nginx:alpine AS final
WORKDIR /usr/share/nginx/html
COPY --from=build /app/publish/wwwroot .
COPY src/BlazorDashboard/nginx.conf /etc/nginx/nginx.conf
EXPOSE 80
