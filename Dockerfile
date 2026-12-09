FROM mcr.microsoft.com/dotnet/sdk:10.0 AS source
WORKDIR /src
COPY Directory.Build.props .
COPY shared/ shared/
COPY apps/ apps/

FROM source AS publish-booking
RUN dotnet publish apps/BookingService -c Release -o /out /p:UseAppHost=false

FROM source AS publish-payment
RUN dotnet publish apps/PaymentService -c Release -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN mkdir /data && chown app:app /data
USER app

FROM runtime AS booking
COPY --from=publish-booking /out/ .
ENTRYPOINT ["dotnet", "BookingService.dll"]

FROM runtime AS payment
COPY --from=publish-payment /out/ .
ENTRYPOINT ["dotnet", "PaymentService.dll"]
