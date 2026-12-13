FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Shared/Shared.csproj Shared/
COPY GenAiWorker/GenAiWorker.csproj GenAiWorker/
RUN dotnet restore GenAiWorker/GenAiWorker.csproj
COPY . .
RUN dotnet publish GenAiWorker/GenAiWorker.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "GenAiWorker.dll"]