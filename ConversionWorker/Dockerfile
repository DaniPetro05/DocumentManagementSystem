FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY ConversionWorker/ConversionWorker.csproj ConversionWorker/
COPY Shared/Shared.csproj Shared/
RUN dotnet restore ConversionWorker/ConversionWorker.csproj
COPY . .
RUN dotnet publish ConversionWorker/ConversionWorker.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
RUN apt-get update && apt-get install -y --no-install-recommends \
    libreoffice-writer \
    libreoffice-draw \
    fonts-liberation \
    fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "ConversionWorker.dll"]