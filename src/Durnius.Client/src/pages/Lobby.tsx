import { useEffect, useMemo, useState } from "react";
import { useNavigate, useSearchParams } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import LeaderboardPanel from "../components/LeaderboardPanel";
import { errorMessage, getLobbies } from "../lib/api";
import type { LobbyDto } from "../lib/api";
import { notifyUnauthorized } from "../lib/auth";
import { GameClient, isUnauthorizedError } from "../lib/protocol";

const GUID_RE =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

const MAX_BUY_IN = 10_000;

function extractLobbyId(value: string): string | null {
  const trimmed = value.trim();
  if (!trimmed) return null;
  if (GUID_RE.test(trimmed)) return trimmed;

  try {
    const url = new URL(trimmed, window.location.origin);
    const fromQuery = url.searchParams.get("join") ?? url.searchParams.get("lobby");
    if (fromQuery && GUID_RE.test(fromQuery)) return fromQuery;
    const match = url.pathname.match(
      /\/join\/([0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12})/i
    );
    if (match?.[1]) return match[1];
  } catch {
    // not a URL
  }

  const embedded = trimmed.match(
    /[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}/i
  );
  return embedded?.[0] ?? null;
}

function gameLabel(gameType: string): string {
  return gameType === "karas" ? "Karas" : gameType === "durnius" ? "Durnius" : gameType;
}

function gameRoute(gameType: string, lobbyId: string): string {
  if (gameType === "karas") return `/karas?lobby=${encodeURIComponent(lobbyId)}`;
  return `/durnius?lobby=${encodeURIComponent(lobbyId)}`;
}

export default function Lobby() {
  const { username } = useAuth();
  const navigate = useNavigate();
  const [searchParams] = useSearchParams();

  const [lobbies, setLobbies] = useState<LobbyDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [joinInput, setJoinInput] = useState(searchParams.get("join") ?? "");
  const [joinError, setJoinError] = useState<string | null>(null);

  const [showCreate, setShowCreate] = useState(false);
  const [createGameType, setCreateGameType] = useState<"karas" | "durnius">("durnius");
  const [createCapacity, setCreateCapacity] = useState(2);
  const [createBuyIn, setCreateBuyIn] = useState("0");
  const [creating, setCreating] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);

  async function load() {
    setLoading(true);
    setError(null);
    try {
      const publicLobbies = await getLobbies();
      setLobbies(publicLobbies);
    } catch (err) {
      setError(errorMessage(err));
    } finally {
      setLoading(false);
    }
  }

  useEffect(() => {
    void load();
  }, []);

  useEffect(() => {
    const join = searchParams.get("join");
    const game = searchParams.get("game");
    const id = join ? extractLobbyId(join) : null;
    if (id && (game === "karas" || game === "durnius")) {
      navigate(gameRoute(game, id), { replace: true });
    }
  }, [navigate, searchParams]);

  useEffect(() => {
    if (createGameType === "karas") {
      setCreateCapacity(2);
    } else {
      setCreateCapacity((value) => Math.min(6, Math.max(2, value)));
    }
  }, [createGameType]);

  const grouped = useMemo(() => {
    const byType = new Map<string, LobbyDto[]>();
    for (const lobby of lobbies) {
      const list = byType.get(lobby.gameType) ?? [];
      list.push(lobby);
      byType.set(lobby.gameType, list);
    }
    return ["karas", "durnius"]
      .filter((type) => byType.has(type))
      .map((type) => ({ type, items: byType.get(type)! }));
  }, [lobbies]);

  function openLobby(lobby: LobbyDto) {
    navigate(gameRoute(lobby.gameType, lobby.id));
  }

  function joinById() {
    const id = extractLobbyId(joinInput);
    if (!id) {
      setJoinError("Enter a valid lobby ID or invite link.");
      return;
    }
    setJoinError(null);
    navigate(`/join/${id}`);
  }

  async function handleCreate() {
    const buyIn = Number(createBuyIn);
    if (!Number.isInteger(buyIn) || buyIn < 0 || buyIn > MAX_BUY_IN) {
      setCreateError(`Buy-in must be a whole number between 0 and ${MAX_BUY_IN} gold.`);
      return;
    }

    setCreating(true);
    setCreateError(null);
    const client = new GameClient();
    try {
      await client.start();
      const lobby = await client.createPrivateLobby(
        createGameType,
        createCapacity,
        buyIn
      );
      navigate(gameRoute(lobby.gameType, lobby.id));
    } catch (err) {
      if (isUnauthorizedError(err)) {
        notifyUnauthorized();
        return;
      }
      setCreateError(errorMessage(err));
      setCreating(false);
    } finally {
      void client.stop();
    }
  }

  return (
    <div className="lobby-page">
      <div className="page-head">
        <h1>Welcome back{username ? `, ${username}` : ""}.</h1>
        <p className="muted">Pick a public lobby, or create a private one.</p>
      </div>

      {error && (
        <div className="alert alert-error" role="alert">
          {error}
        </div>
      )}

      <div className="panel">
        <div className="panel-head">
          <h2>Public lobbies</h2>
          <button type="button" className="btn btn-sm" onClick={() => void load()} disabled={loading}>
            {loading ? "Loading…" : "Refresh"}
          </button>
        </div>

        {loading ? (
          <p className="muted">Loading lobbies…</p>
        ) : grouped.length === 0 ? (
          <p className="muted">No public lobbies available.</p>
        ) : (
          <div className="lobby-sections">
            {grouped.map((group) => (
              <section key={group.type} className="lobby-section">
                <h3 className="lobby-section-title">{gameLabel(group.type)}</h3>
                <div className="lobby-list">
                  {group.items.map((lobby) => {
                    const full = lobby.count >= lobby.capacity;
                    return (
                      <div key={lobby.id} className="lobby-row">
                        <div className="lobby-row-main">
                          <strong>{lobby.name}</strong>
                          <span className="muted">
                            {gameLabel(lobby.gameType)} · {lobby.count}/{lobby.capacity} players ·{" "}
                            {lobby.buyIn > 0 ? `${lobby.buyIn} gold buy-in` : "Free"}
                          </span>
                        </div>
                        <button
                          type="button"
                          className="btn btn-primary btn-sm"
                          onClick={() => openLobby(lobby)}
                          disabled={full}
                          title={full ? "Lobby is full" : "Join lobby"}
                        >
                          {full ? "Full" : "Join"}
                        </button>
                      </div>
                    );
                  })}
                </div>
              </section>
            ))}
          </div>
        )}
      </div>

      <div className="panel">
        <h2>Join private lobby</h2>
        <p className="muted">Paste a lobby ID or invite link.</p>
        <div className="lobby-join-row">
          <input
            className="input"
            value={joinInput}
            onChange={(e) => setJoinInput(e.target.value)}
            placeholder="Lobby ID or link"
            aria-label="Private lobby ID or link"
          />
          <button type="button" className="btn btn-primary" onClick={joinById}>
            Join
          </button>
        </div>
        {joinError && (
          <div className="alert alert-error" role="alert">
            {joinError}
          </div>
        )}
      </div>

      <div className="panel">
        <div className="panel-head">
          <div>
            <h2>Private lobby</h2>
            <p className="muted">Create a private lobby and share its link.</p>
          </div>
          {!showCreate && (
            <button type="button" className="btn btn-primary" onClick={() => setShowCreate(true)}>
              Create private lobby
            </button>
          )}
        </div>

        {showCreate && (
          <div className="lobby-create-form">
            <label className="field">
              <span>Game</span>
              <select
                className="input"
                value={createGameType}
                onChange={(e) => setCreateGameType(e.target.value as "karas" | "durnius")}
              >
                <option value="karas">Karas</option>
                <option value="durnius">Durnius</option>
              </select>
            </label>
            <label className="field">
              <span>Players</span>
              <select
                className="input"
                value={createCapacity}
                onChange={(e) => setCreateCapacity(Number(e.target.value))}
                disabled={createGameType === "karas"}
              >
                {(createGameType === "karas" ? [2] : [2, 3, 4, 5, 6]).map((n) => (
                  <option key={n} value={n}>
                    {n}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              <span>Buy-in (gold, 0 = free)</span>
              <input
                className="input"
                type="number"
                min={0}
                max={MAX_BUY_IN}
                step={1}
                value={createBuyIn}
                onChange={(e) => setCreateBuyIn(e.target.value)}
              />
            </label>
            <button type="button" className="btn btn-primary" onClick={() => void handleCreate()} disabled={creating}>
              {creating ? "Creating…" : "Create"}
            </button>
            <button type="button" className="btn" onClick={() => setShowCreate(false)} disabled={creating}>
              Cancel
            </button>
          </div>
        )}

        {createError && (
          <div className="alert alert-error" role="alert">
            {createError}
          </div>
        )}
      </div>

      <LeaderboardPanel />
    </div>
  );
}
