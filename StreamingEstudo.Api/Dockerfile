FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY StreamingEstudo.Api/StreamingEstudo.Api.csproj StreamingEstudo.Api/
RUN dotnet restore StreamingEstudo.Api/StreamingEstudo.Api.csproj
COPY StreamingEstudo.Api/ StreamingEstudo.Api/
RUN dotnet publish StreamingEstudo.Api/StreamingEstudo.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
EXPOSE 5200
ENTRYPOINT ["dotnet", "StreamingEstudo.Api.dll"]