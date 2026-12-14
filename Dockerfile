# Tek konteyner (Render, Koyeb vb.): arayüz derlenir ve API'nin wwwroot'una konur; API hem ekranları hem /api'yi sunar.
# Yerel/sunucu kurulumu için nginx'li docker-compose.yml kullanılır.
FROM node:22-alpine AS web
WORKDIR /src
COPY frontend/package.json frontend/package-lock.json ./
RUN npm ci
COPY frontend/ .
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY backend/Sds.Api/Sds.Api.csproj Sds.Api/
RUN dotnet restore Sds.Api/Sds.Api.csproj
COPY backend/Sds.Api/ Sds.Api/
RUN dotnet publish Sds.Api/Sds.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
# PDF raporları (QuestPDF/Skia) yazı tipi çözümlemesi için fontconfig ister.
RUN apt-get update && apt-get install -y --no-install-recommends libfontconfig1 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
COPY --from=web /src/dist ./wwwroot
ENV ASPNETCORE_URLS=http://+:8080 ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
EXPOSE 8080
ENTRYPOINT ["dotnet", "Sds.Api.dll"]
