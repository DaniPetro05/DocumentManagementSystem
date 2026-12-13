FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS base
WORKDIR /app
EXPOSE 8090
ENV ASPNETCORE_URLS=http://+:8090
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["GenAiWorker/GenAiWorker.csproj", "."]
RUN dotnet restore "GenAiWorker/GenAiWorker.csproj"
COPY . .
RUN dotnet build "GenAiWorker/GenAiWorker.csproj" -c $BUILD_CONFIGURATION -o /app/build
FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "GenAiWorker/GenAiWorker.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false
FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "GenAiWorker.dll"]
