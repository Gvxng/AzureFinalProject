FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY *.csproj ./
RUN dotnet restore
COPY . ./
ARG BOOKING_BUILD_ID=local
RUN dotnet publish --configuration Release --no-restore --output /out /p:UseAppHost=false \
    /p:InformationalVersion="$BOOKING_BUILD_ID" /p:IncludeSourceRevisionInInformationalVersion=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
ARG BOOKING_BUILD_ID=local
LABEL org.opencontainers.image.version="$BOOKING_BUILD_ID"
WORKDIR /app
COPY --from=build /out ./
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "CampusResourceBooking.Api.dll"]
