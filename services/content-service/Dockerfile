FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY services/content-service/ services/content-service/
COPY shared/ shared/
COPY Directory.Packages.props ./
RUN dotnet publish services/content-service/Content.API/Content.API.csproj -c Release -o /app/publish

# ADR-002 F3: the content worker (video to HLS) is the same build with ffmpeg; run with --worker. Build it with --target worker.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS worker
RUN apt-get update && apt-get install -y --no-install-recommends ffmpeg && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
USER app
ENTRYPOINT ["dotnet", "Content.API.dll", "--worker"]

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "Content.API.dll"]
