# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Carbot.web.csproj ./
RUN dotnet restore Carbot.web.csproj

COPY . ./

# publish to /app (project named explicitly so a stray .sln can't confuse MSBuild)
RUN dotnet publish Carbot.web.csproj -c Release -o /app --no-restore

# Runtime stage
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
