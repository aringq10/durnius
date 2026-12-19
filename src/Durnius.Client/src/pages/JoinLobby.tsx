import { useEffect, useState } from "react";
import { Link, useNavigate, useParams } from "react-router-dom";
import { errorMessage } from "../lib/api";
import { notifyUnauthorized } from "../lib/auth";
import { GameClient, isUnauthorizedError } from "../lib/protocol";

const GUID_RE =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[1-5][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

function gameRoute(gameType: string, lobbyId: string): string {
  if (gameType === "karas") return `/karas?lobby=${encodeURIComponent(lobbyId)}`;
  return `/durnius?lobby=${encodeURIComponent(lobbyId)}`;
}

export default function JoinLobby() {
  const { lobbyId } = useParams<{ lobbyId: string }>();
  const navigate = useNavigate();
  const id = lobbyId?.trim() ?? "";
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (!GUID_RE.test(id)) {
      setError("This lobby ID is not valid.");
      return;
    }

    const client = new GameClient();
    let cancelled = false;

    void (async () => {
      try {
        await client.start();
        const lobby = await client.getLobby(id);
        if (cancelled) return;
        if (!lobby) {
          setError("Lobby not found.");
          return;
        }
        navigate(gameRoute(lobby.gameType, lobby.id), { replace: true });
      } catch (err) {
        if (cancelled) return;
        if (isUnauthorizedError(err)) {
          notifyUnauthorized();
          return;
        }
        setError(errorMessage(err));
      } finally {
        await client.stop();
      }
    })();

    return () => {
      cancelled = true;
      void client.stop();
    };
  }, [id, navigate]);

  return (
    <div className="panel">
      <h1>Join lobby</h1>
      {error ? (
        <>
          <div className="alert alert-error" role="alert">
            {error}
          </div>
          <Link className="btn btn-primary" to="/lobby">
            Back to lobby
          </Link>
        </>
      ) : (
        <p className="muted">Joining lobby…</p>
      )}
    </div>
  );
}
