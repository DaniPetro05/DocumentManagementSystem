## HOWTO: Unit-Tests, Integration-Test & Batch-Processor

### Unit-Test

1. Root Ordner oder Tests Ordner gehen.

2. Befehl ausführen:
   Falls Root Ordner:
      dotnet test Tests/DocumentManagementSystem.Tests/
   
   Falls Tests Ordner:
      dotnet test 

3. Erwartet: 17/17 Tests PASS


### Integration-Test

1. Container starten:
   docker compose up -d postgres rabbitmq minio conversion-worker

2. Test ausführen:
   dotnet test IntegrationTests/ --verbosity normal

3. Erwartet: 3/3 Tests PASS

### Batch-Processor

1. Container starten:
   docker compose up -d batch-processor

2. Logs prüfen:
   docker compose logs batch-processor

   Erwartete Antwort (Beispiel):
   "Found 2 file(s) to process."
   "Committed 4 entries."

3. DB verifizieren:
   docker compose exec -it postgres psql -U postgres -d documentsystem
   Im interktivem psql:
   SELECT * FROM "AccessLogs";

   Antwort mit 4 rows erwartet. (Beispiel)

Hinweis: Verarbeitete XML-Dateien werden nach ./BatchProcessor/archive/
verschoben. Für einen erneuten Testlauf die Dateien nach sample-logs zurückkopieren.