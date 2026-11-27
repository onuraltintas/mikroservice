FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY services/site-management-service/ services/site-management-service/
COPY shared/ shared/
COPY Directory.Packages.props ./
RUN dotnet publish services/site-management-service/SiteManagement.API/SiteManagement.API.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
RUN mkdir -p /var/lib/site-management/attachments \
    && chown -R app:app /var/lib/site-management
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "SiteManagement.API.dll"]
