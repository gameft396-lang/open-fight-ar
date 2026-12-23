# Build from repo root so `include_str!("../../shared/game_spec.json")` resolves cleanly.
FROM rust:1.85-slim AS builder
WORKDIR /app

COPY shared ./shared
COPY server/Cargo.toml server/Cargo.lock* ./server/
COPY server/src ./server/src

WORKDIR /app/server
RUN cargo build --release

FROM debian:bookworm-slim AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates && rm -rf /var/lib/apt/lists/*
COPY --from=builder /app/server/target/release/open_light_wars_server /usr/local/bin/open_light_wars_server

ENV PORT=8080
ENV RUST_LOG=open_light_wars_server=info
EXPOSE 8080

CMD ["open_light_wars_server"]
