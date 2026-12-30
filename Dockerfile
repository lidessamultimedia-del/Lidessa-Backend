# Build en dos etapas: la imagen final no lleva el SDK completo de .NET,
# solo el runtime — más liviana y más rápida de desplegar en Render.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY Lidessa.Api/Lidessa.Api.csproj Lidessa.Api/
RUN dotnet restore Lidessa.Api/Lidessa.Api.csproj

COPY Lidessa.Api/ Lidessa.Api/
RUN dotnet publish Lidessa.Api/Lidessa.Api.csproj -c Release -o /app/out

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/out .

# Render asigna el puerto real en la variable de entorno PORT; ASP.NET Core
# tiene que escuchar ahí en vez de en el 5144 que se usa en desarrollo local.
ENV ASPNETCORE_URLS=http://+:10000
EXPOSE 10000

ENTRYPOINT ["dotnet", "Lidessa.Api.dll"]
