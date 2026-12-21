FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY MedicalManager.csproj ./
RUN dotnet restore
COPY . ./
RUN dotnet publish MedicalManager.csproj -c Release -o /app/publish \
    -r linux-x64 --self-contained false -p:PublishReadyToRun=true

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl libleptonica-dev libtesseract-dev \
    && ln -sf /usr/lib/x86_64-linux-gnu/libdl.so.2 /usr/lib/x86_64-linux-gnu/libdl.so \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /data/keys
ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_FORWARDEDHEADERS_ENABLED=true
ENV MEDICALMANAGER_DATA_DIR=/data
EXPOSE 8080
COPY --from=build /app/publish ./
# Tesseract 5.2 loads these exact names from the x64 folder. The publish output replaces /app, so link after the copy.
RUN mkdir -p /app/x64 \
    && ln -sf /usr/lib/x86_64-linux-gnu/liblept.so.5 /app/x64/libleptonica-1.82.0.so \
    && ln -sf /usr/lib/x86_64-linux-gnu/libtesseract.so.5 /app/x64/libtesseract50.so
ENTRYPOINT ["dotnet", "MedicalManager.dll"]
