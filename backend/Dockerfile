FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY MerchantCommerceApi.csproj ./
RUN dotnet restore MerchantCommerceApi.csproj
COPY . ./
RUN dotnet publish MerchantCommerceApi.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish ./
COPY merchant_commerce.db ./merchant_commerce.db
EXPOSE 8080
ENV PORT=8080
ENTRYPOINT ["dotnet", "MerchantCommerceApi.dll"]
