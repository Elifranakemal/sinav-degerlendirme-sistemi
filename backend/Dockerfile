FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY Sds.Api/Sds.Api.csproj Sds.Api/
RUN dotnet restore Sds.Api/Sds.Api.csproj
COPY Sds.Api/ Sds.Api/
RUN dotnet publish Sds.Api/Sds.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
# PDF raporları (QuestPDF/Skia) yazı tipi çözümlemesi için fontconfig ister; Docker'da derlenmedi, ilk kurulumda doğrulanmalı.
RUN apt-get update && apt-get install -y --no-install-recommends libfontconfig1 && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Sds.Api.dll"]
