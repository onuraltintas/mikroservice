FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY services/site-management-service/ services/site-management-service/
COPY shared/ shared/
COPY Directory.Packages.props ./
RUN dotnet publish services/site-management-service/SiteManagement.API/SiteManagement.API.csproj -c Release -o /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0
# 16.12.2026: bills are read on this server without AI: pdftoppm renders PDF pages, zbarimg reads e-Arşiv QR codes, tesseract reads
# text (Turkish and English). Open-source, local; nothing is sent elsewhere.
RUN apt-get update \
    && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-tur tesseract-ocr-eng poppler-utils zbar-tools \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app/publish .
# New named volumes copy this ownership, so the non-root app user can write attachments and the key ring.
RUN mkdir -p /var/lib/site-management/attachments /var/lib/eduplatform/data-protection-keys \
    && chown -R app:app /var/lib/site-management /var/lib/eduplatform
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
USER app
ENTRYPOINT ["dotnet", "SiteManagement.API.dll"]
