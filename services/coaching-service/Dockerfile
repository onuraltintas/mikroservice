FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Copy csproj and restore as distinct layers
COPY ["services/coaching-service/Coaching.API/Coaching.API.csproj", "services/coaching-service/Coaching.API/"]
COPY ["services/coaching-service/Coaching.Application/Coaching.Application.csproj", "services/coaching-service/Coaching.Application/"]
COPY ["services/coaching-service/Coaching.Domain/Coaching.Domain.csproj", "services/coaching-service/Coaching.Domain/"]
COPY ["services/coaching-service/Coaching.Infrastructure/Coaching.Infrastructure.csproj", "services/coaching-service/Coaching.Infrastructure/"]
COPY ["shared/EduPlatform.Shared.Kernel/EduPlatform.Shared.Kernel.csproj", "shared/EduPlatform.Shared.Kernel/"]
COPY ["shared/EduPlatform.Shared.Infrastructure/EduPlatform.Shared.Infrastructure.csproj", "shared/EduPlatform.Shared.Infrastructure/"]
COPY ["shared/EduPlatform.Shared.Security/EduPlatform.Shared.Security.csproj", "shared/EduPlatform.Shared.Security/"]
COPY ["shared/EduPlatform.Shared.Contracts/EduPlatform.Shared.Contracts.csproj", "shared/EduPlatform.Shared.Contracts/"]
COPY ["shared/EduPlatform.Shared.Curriculum/EduPlatform.Shared.Curriculum.csproj", "shared/EduPlatform.Shared.Curriculum/"]

# Package versions are managed centrally for the whole repository.
COPY ["Directory.Packages.props", "./"]
RUN dotnet restore "services/coaching-service/Coaching.API/Coaching.API.csproj"

# Copy everything else and build
COPY . .
WORKDIR "/src/services/coaching-service/Coaching.API"
RUN dotnet build "Coaching.API.csproj" -c Release -o /app/build --no-restore

FROM build AS publish
RUN dotnet publish "Coaching.API.csproj" -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
# Data Protection keys, attachments and CMS media live on named volumes mounted here.
# Creating the mount points owned by the runtime user makes fresh volumes writable;
# volumes created by older root images are fixed by coaching-volume-permissions.
RUN mkdir -p /var/lib/eduplatform/data-protection-keys /var/lib/eduplatform/attachments \
        /var/lib/eduplatform/coaching-cms-media \
    && chown -R "$APP_UID" /var/lib/eduplatform
COPY --from=publish /app/publish .
# Run as the image's built-in non-root user (UID 1654); the service listens on 8080.
USER $APP_UID
ENTRYPOINT ["dotnet", "Coaching.API.dll"]
