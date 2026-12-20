# Durnius

ASP.NET web backend for playing lithuanian card games.

`src/Durnius.Client/` contains a React frontend client.

Developed as a project for the Software system Engineering class in Vilnius
University.

## Running

Docker and Docker Compose are required. See `docker/`, `docker-compose.yml` and
`docker-compose.dev.yml` for more info.

``` bash
# production
docker compose -f docker-compose.yml up --build
# development
docker compose -f docker-compose.yml -f docker-compose.dev.yml up --build
```

Or use the bash script:

``` bash
# production
./dev prod up --build
# development
./dev up --build
```

## Observability

The production Compose stack sends backend metrics and traces through the
OpenTelemetry Collector. Prometheus scrapes the Collector's metrics, and
Grafana provisions the Durnius service overview dashboard automatically.

- Grafana: <http://localhost:3000>
- Prometheus metrics and alert status: <http://localhost:9090>

The Prometheus rules alert on sustained high HTTP 5xx rates, high p95 request
latency, and an unavailable Collector scrape target.

## Test coverage

`./coverage` runs the tests with the Coverlet data collector and renders the
resulting Cobertura data as a browsable HTML report (ReportGenerator is pinned
as a local .NET tool in `dotnet-tools.json`):

``` bash
./coverage          # writes TestResults/CoverageReport/index.html
./coverage --open   # ...and opens it in the default browser
```
