FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY BatchProcessor/BatchProcessor.csproj BatchProcessor/
RUN dotnet restore BatchProcessor/BatchProcessor.csproj
COPY BatchProcessor/ BatchProcessor/
RUN dotnet publish BatchProcessor/BatchProcessor.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "BatchProcessor.dll"]