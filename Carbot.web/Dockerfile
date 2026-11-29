# Build stage
# Runs on the build machine's own architecture (fast, no emulation) and cross-compiles
# for the target platform, so one build produces images for both amd64 and arm64 servers.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS build
ARG TARGETARCH
WORKDIR /src

COPY Carbot.web.csproj ./
RUN dotnet restore Carbot.web.csproj -a $TARGETARCH

COPY . ./

# publish to /app (project named explicitly so a stray .sln can't confuse MSBuild)
RUN dotnet publish Carbot.web.csproj -c Release -a $TARGETARCH -o /app --no-restore

# Runtime stage (pulled for the target platform)
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS final
WORKDIR /app

COPY --from=build /app ./

# Commit SHA, passed in by CI; shown on /health so you can see what's deployed
ARG APP_VERSION=dev
ENV APP_VERSION=$APP_VERSION

ENV ASPNETCORE_URLS=http://+:5000
EXPOSE 5000

# Run as the non-root user that ships with the .NET 8 images
USER $APP_UID

ENTRYPOINT ["dotnet", "Carbot.web.dll"]
