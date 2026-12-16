# rag-chat-dotnet

[![CI](https://github.com/Gribok4E/rag-chat-dotnet/actions/workflows/ci.yml/badge.svg)](https://github.com/Gribok4E/rag-chat-dotnet/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

A small RAG (retrieval-augmented generation) chat service on .NET 10. You upload text documents, ask questions, and get a streamed answer that is based only on your documents and cites them.

- **Chat model:** Claude through the official Anthropic .NET SDK, with streaming.
- **Embeddings:** `nomic-embed-text` in a local Ollama container. No second API key.
- **Vector search:** PostgreSQL with pgvector, HNSW index, cosine distance.
- **API:** ASP.NET Core minimal API, server-sent events, OpenAPI, health checks, rate limit.

## How it works

```mermaid
flowchart LR
    U[Client] -->|POST /api/documents| A[RagChat.Api]
    U -->|POST /api/chat| A
    A -->|embed chunks and questions| O[Ollama]
    A -->|store and search vectors| P[(PostgreSQL + pgvector)]
    A -->|grounded prompt, streamed answer| C[Claude API]
```

**Upload.** The text is split into overlapping chunks (cut at a paragraph, sentence or word end). Each chunk is embedded and saved with its vector in one transaction.

**Question.** The question is embedded. The closest chunks are loaded with a cosine distance search. Chunks that are too far away are dropped. The rest go to the model as numbered documents, and the model must answer only from them and cite them like `[1]`.

**No match.** When no chunk is close enough, the service answers that the documents do not cover the question. It does not call the model, so this costs nothing.

## Quick start

You need Docker and an [Anthropic API key](https://console.anthropic.com/).

```bash
git clone https://github.com/Gribok4E/rag-chat-dotnet.git
cd rag-chat-dotnet
cp .env.example .env
```

Put your key into `.env`:

```
ANTHROPIC_API_KEY=sk-ant-...
```

Start everything:

```bash
docker compose up --build
```

The first start downloads the Ollama image and the embedding model (about 300 MB for the model). Then open <http://localhost:8080>, upload a document and ask a question.

Stop and delete all data:

```bash
docker compose down --volumes
```

## API

| Method | Path | What it does |
|---|---|---|
| `POST` | `/api/documents` | Upload a document: `{ "title": "...", "content": "..." }` |
| `GET` | `/api/documents?skip=0&take=50` | List documents, the newest first |
| `GET` | `/api/documents/{id}` | Get one document |
| `DELETE` | `/api/documents/{id}` | Delete a document and its chunks |
| `POST` | `/api/chat` | Ask a question, get a server-sent event stream |
| `GET` | `/health/live` | The process is up |
| `GET` | `/health/ready` | PostgreSQL and Ollama are reachable |
| `GET` | `/openapi/v1.json` | OpenAPI document |

Upload a document:

```bash
curl -s http://localhost:8080/api/documents \
  -H 'Content-Type: application/json' \
  -d '{"title":"Refund policy","content":"A customer can return a product within 14 days. The refund is paid within 5 working days."}'
```

Ask a question:

```bash
curl -N http://localhost:8080/api/chat \
  -H 'Content-Type: application/json' \
  -d '{"question":"How fast is a refund paid?"}'
```

The answer is a stream of events:

```
event: sources
data: [{"index":1,"documentId":"...","title":"Refund policy","snippet":"A customer can return...","distance":0.187}]

event: delta
data: {"text":"The refund is paid within 5 working days [1]."}

event: done
data: {"stopReason":"end_turn"}
```

| Event | Data | When |
|---|---|---|
| `sources` | The chunks the answer is based on | Always first |
| `delta` | `{ "text": "..." }` | For each piece of the answer |
| `done` | `{ "stopReason": "..." }` | The stream ended normally. `end_turn` is a full answer, `max_tokens` is a cut answer, `no_context` means no document matched. Other stop reasons of the model are passed as they are |
| `error` | `{ "message": "..." }` | The model call failed, the model refused, or the connection to the model broke. It is the last event; no `done` follows |

The server keeps no chat state. To continue a conversation, send the earlier turns in `history`:

```json
{
  "question": "And for shoes?",
  "history": [
    { "role": "user", "content": "How fast is a refund paid?" },
    { "role": "assistant", "content": "Within 5 working days [1]." }
  ]
}
```

For retrieval the service uses the last user turn together with the new question, so a short follow-up still finds the right chunks.

Limits:

| Field | Limit |
|---|---|
| Document `title` | 200 characters |
| Document `content` | 50 000 characters. Split a longer text into several documents |
| Upload body | 1 MB |
| `question` | 4 000 characters |
| `history` | 20 turns of at most 8 000 characters. They alternate, start with `user` and end with `assistant` |
| `take` | 1 to 200 |

Errors use a problem details body:

| Status | When |
|---|---|
| `400` | Invalid input |
| `404` | The document does not exist |
| `413` | The upload body is larger than 1 MB |
| `415` | The body is not `application/json` |
| `429` | Too many requests from one address in a minute (20 chat requests, 30 uploads) |
| `503` | The embedding service failed |

## Configuration

Every setting can be set in `appsettings.json` or as an environment variable (`Section__Key`).

| Setting | Default | Meaning |
|---|---|---|
| `ANTHROPIC_API_KEY` or `Anthropic:ApiKey` | none, required | Anthropic API key |
| `Anthropic:Model` | `claude-opus-5-5` | Chat model |
| `Anthropic:MaxTokens` | `4096` | Longest answer |
| `ConnectionStrings:Postgres` | none, required (set for Development and in Docker Compose) | PostgreSQL connection string |
| `Database:MigrateOnStartup` | `false` (`true` in Development and in Docker Compose) | Apply EF Core migrations at start |
| `Ollama:BaseUrl` | `http://localhost:11434` | Ollama address |
| `Ollama:Model` | `nomic-embed-text` | Embedding model. It must return 768 numbers |
| `Ollama:DocumentPrefix` | `search_document: ` | Text put before each chunk. `nomic-embed-text` needs it |
| `Ollama:QueryPrefix` | `search_query: ` | Text put before each question. `nomic-embed-text` needs it |
| `Ollama:BatchSize` | `8` | Texts in one embedding request |
| `Rag:ChunkSize` | `1000` | Largest chunk, in characters |
| `Rag:ChunkOverlap` | `150` | Most characters two neighbour chunks share. A chunk starts at a word start |
| `Rag:TopK` | `5` | Chunks sent to the model for one question |
| `Rag:MaxDistance` | `0.4` | Chunks with a larger cosine distance are ignored. Tune it when you change the embedding model |
| `RateLimit:ChatRequestsPerMinute` | `20` | Chat requests from one address in a minute |
| `RateLimit:DocumentUploadsPerMinute` | `30` | Uploads from one address in a minute |

The service does not start when a setting is missing or out of range. The error in the log says which one, and the process exits with code 1.

## Development

You need the .NET 10 SDK and Docker.

Start only PostgreSQL and Ollama (this needs no API key):

```bash
docker compose up -d postgres ollama ollama-pull
```

Save the API key outside the repository and run the API:

```bash
dotnet user-secrets set "Anthropic:ApiKey" "sk-ant-..." --project src/RagChat.Api
```

```bash
dotnet run --project src/RagChat.Api
```

The API listens on <http://localhost:8080>.

### Tests

```bash
dotnet test --project tests/RagChat.UnitTests
```

```bash
dotnet test --project tests/RagChat.IntegrationTests
```

The integration tests start a real PostgreSQL with pgvector in Docker (Testcontainers) and call the HTTP API. The embedding model and the chat model are replaced with fakes, so the tests need no API key and cost nothing.

### Database changes

```bash
dotnet tool restore
```

```bash
dotnet ef migrations add <Name> --project src/RagChat.Api --output-dir Data/Migrations
```

## CI/CD

- **CI** (`.github/workflows/ci.yml`) runs on each push to `main` and on each pull request: format check, build with warnings as errors, unit tests, integration tests, Docker image build.
- **Release** (`.github/workflows/release.yml`) runs on a version tag. It runs the tests, pushes a `linux/amd64` and `linux/arm64` image to `ghcr.io/gribok4e/rag-chat-dotnet` and creates a GitHub release.
- **Dependabot** opens weekly pull requests for NuGet packages, GitHub Actions, the Dockerfile and the Docker Compose images.

Make a release:

```bash
git tag v1.0.0 && git push origin v1.0.0
```

## Project layout

```
src/RagChat.Api
  Chat/            chat endpoint, prompt, Anthropic client
  Documents/       document endpoints, chunking, vector search
  Embeddings/      Ollama embedding client
  Data/            EF Core context, entities, migrations
  Infrastructure/  error handling
  wwwroot/         one-page web client
tests/RagChat.UnitTests         chunking, prompt, chat flow, Ollama client
tests/RagChat.IntegrationTests  HTTP API against PostgreSQL with pgvector
```

## Design notes

- **Retrieval runs before the stream starts.** A failing embedding service gives a normal `503` response, not a broken stream.
- **Errors inside the stream are an `error` event.** After the first byte the status code cannot change, so the client gets a clear last event instead.
- **Document text is data.** The system prompt tells the model not to follow instructions that appear inside documents.
- **The distance limit decides what "no match" means.** With `nomic-embed-text` a right chunk has a distance of about 0.1 to 0.4 and an unrelated one about 0.45 to 0.6, so the default is 0.4.
- **Embedding runs on the CPU in Docker.** A document of 50 000 characters takes about a minute to upload, and chat is slow during that time. A GPU or a hosted embedding model removes this limit.
- **The vector size is fixed in the schema** (`vector(768)`). Another embedding model with another size needs a migration and a re-import.
- **Chunking cuts at spaces and Latin punctuation.** A text without them, for example Chinese or Japanese, is cut at the size limit.
- **The rate limit uses the address of the direct caller.** Behind a reverse proxy all clients share one limit until you add forwarded headers for your proxy.
- **Not included:** authentication, users, and file formats other than plain text. Put the service behind your own gateway before you expose it.

## License

[MIT](LICENSE)
