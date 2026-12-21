import {
  HubConnectionBuilder,
  HubConnectionState,
  HttpError,
  LogLevel,
} from "@microsoft/signalr";
import type { HubConnection } from "@microsoft/signalr";
import { useEffect, useRef, useState } from "react";
import { API_URL, errorMessage } from "./api";
import { getToken, notifyUnauthorized } from "./auth";
import type { CardDto, Suit } from "./cards";
import { useAuth } from "../auth/AuthContext";

export { HubConnectionState };

export type GameType = "karas" | "durnius";

/** LobbyUpdate payload (see LobbyUpdateDto in Durnius.Web). */
export interface LobbyStateDto {
  id: string;
  name: string;
  gameType: string;
  capacity: number;
  count: number;
  players: string[];
  isPrivate: boolean;
  buyIn: number;
}

export interface LobbyClosedDto {
  lobbyId: string;
  reason: string;
}

export interface ChatMessageDto {
  username: string;
  text: string;
  sentAt: string;
}

export const CHAT_MAX_LENGTH = 200;
const CHAT_HISTORY_LIMIT = 100;

// --- Karas messages ---------------------------------------------------------

/** MatchStarted payload; `you` is 1 or 2, matching player1/player2. */
export interface KarasMatchStartDto {
  you: 1 | 2;
  player1: string;
  player2: string;
  player1Count: number;
  player2Count: number;
}

export interface KarasDrawStatusDto {
  player1Drawn: boolean;
  player2Drawn: boolean;
}

export interface KarasWarPairDto {
  player1: CardDto;
  player2: CardDto;
}

export interface KarasRoundResultDto {
  roundWinner: number;
  player1Card: CardDto;
  player2Card: CardDto;
  war: KarasWarPairDto[];
  player1Count: number;
  player2Count: number;
  gameOver: boolean;
  gameWinner: number;
}

// --- Durnius messages -------------------------------------------------------

export interface DurniusPlayedCardDto {
  playerIndex: number;
  attackCard: CardDto;
  defenseCard: CardDto | null;
}

export interface DurniusRoundResultDto {
  attacker: number;
  defender: number;
  defenderTookCards: boolean;
  cardsOnTable: DurniusPlayedCardDto[];
  playerCardCounts: number[];
  nextAttacker: number;
  finishedPlayers: number[];
  playerPlacements: number[];
  gameOver: boolean;
  gameWinner: number | null;
  gameLoser: number | null;
}

export interface DurniusStandingDto {
  playerIndex: number;
  username: string;
  placement: number;
}

/** Private GameState/MatchStarted payload; only `hand` differs per player. */
export interface DurniusStateDto {
  you: number;
  players: string[];
  hand: CardDto[];
  cardCounts: number[];
  table: DurniusPlayedCardDto[];
  passedAttackers: number[];
  deckCount: number;
  trumpSuit: Suit;
  trumpCard: CardDto;
  currentAttacker: number;
  currentDefender: number;
  lastRound: DurniusRoundResultDto | null;
  finishedPlayers: number[];
  playerPlacements: number[];
  gameOver: boolean;
  gameWinner: number | null;
  gameLoser: number | null;
}

/** Move shapes accepted by DurniusMatch.MakeMove. */
export type DurniusMove =
  | { type: "attack"; card: CardDto }
  | { type: "defend"; attackCard: CardDto; defenseCard: CardDto }
  | { type: "transfer"; card: CardDto }
  | { type: "pass" }
  | { type: "take" };

// --- Transport --------------------------------------------------------------

const RECONNECT_DELAYS_MS = [0, 2000, 10000, 30000];

export function isUnauthorizedError(error: unknown): boolean {
  if (error instanceof HttpError) {
    return error.statusCode === 401 || error.statusCode === 403;
  }
  // Failed negotiation wraps the original HttpError in a plain Error and
  // only keeps its message, e.g. "Failed to complete negotiation with the
  // server: Error: Unauthorized: Status code '401'".
  const message = errorMessage(error);
  return /Status code '(401|403)'|negotiate '(401|403)'/.test(message);
}

/** Thin typed wrapper around the /hubs/lobby SignalR connection. */
export class GameClient {
  private readonly connection: HubConnection;

  constructor() {
    this.connection = new HubConnectionBuilder()
      .withUrl(`${API_URL}/hubs/lobby`, {
        accessTokenFactory: () => getToken() ?? "",
      })
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds(retryContext) {
          if (isUnauthorizedError(retryContext.retryReason)) {
            return null;
          }
          return RECONNECT_DELAYS_MS[retryContext.previousRetryCount] ?? null;
        },
      })
      .configureLogging(LogLevel.Warning)
      .build();
  }

  get state(): HubConnectionState {
    return this.connection.state;
  }

  on<T>(method: string, handler: (payload: T) => void): void {
    this.connection.on(method, handler);
  }

  onReconnecting(handler: () => void): void {
    this.connection.onreconnecting(handler);
  }

  onReconnected(handler: () => void): void {
    this.connection.onreconnected(handler);
  }

  onClose(handler: (error?: Error) => void): void {
    this.connection.onclose(handler);
  }

  start(): Promise<void> {
    return this.connection.start();
  }

  stop(): Promise<void> {
    return this.connection.stop();
  }

  join(lobbyId: string): Promise<void> {
    return this.connection.invoke("JoinLobby", lobbyId);
  }

  leave(): Promise<void> {
    return this.connection.invoke("LeaveLobby");
  }

  move(move: unknown): Promise<void> {
    return this.connection.invoke("MakeMove", move);
  }

  sendChat(text: string): Promise<void> {
    return this.connection.invoke("SendChat", text);
  }

  createPrivateLobby(
    gameType: string,
    capacity: number,
    buyIn = 0
  ): Promise<{
    id: string;
    name: string;
    gameType: string;
    capacity: number;
    count: number;
    isPrivate: boolean;
    isOwner: boolean;
    buyIn: number;
  }> {
    return this.connection.invoke(
      "CreatePrivateLobby",
      gameType,
      capacity,
      buyIn
    );
  }

  cancelPrivateLobby(lobbyId: string): Promise<void> {
    return this.connection.invoke("CancelPrivateLobby", lobbyId);
  }

  getLobby(lobbyId: string): Promise<{
    id: string;
    name: string;
    gameType: string;
    capacity: number;
    count: number;
    isPrivate: boolean;
    buyIn: number;
  } | null> {
    return this.connection.invoke("GetLobby", lobbyId);
  }
}

// --- Session hook -----------------------------------------------------------

export interface GameSessionHandlers<TStart, TRound> {
  onJoinRejected?: (reason: string) => void;
  onLobby?: (state: LobbyStateDto) => void;
  onLobbyClosed?: (payload: LobbyClosedDto) => void;
  onMatchStarted: (state: TStart) => void;
  onGameState?: (state: TStart) => void;
  onDrawStatus?: (status: KarasDrawStatusDto) => void;
  onRoundResult?: (result: TRound) => void;
  onMatchEnded?: (winner: number) => void;
  onMatchStandings?: (standings: DurniusStandingDto[]) => void;
  /**
   * Called after a reconnect. Return false to skip the automatic re-join
   * (useful when the match is already over).
   */
  onReconnect?: () => void | boolean;
}

export interface GameSession<TMove = unknown> {
  state: HubConnectionState;
  connected: boolean;
  error: string | null;
  actionError: string | null;
  chat: ChatMessageDto[];
  chatError: string | null;
  join: () => Promise<void>;
  leave: () => Promise<void>;
  move: (move: TMove) => Promise<void>;
  sendChat: (text: string) => Promise<void>;
  /** Tears the connection down and starts over (after a fatal error). */
  retry: () => void;
}

/** Rejections that can be resolved by re-joining once the old session is gone. */
const RETRYABLE_REJECTIONS = new Set([
  "Already in this lobby",
  "Already in another lobby",
  "Already in a match",
]);

async function joinAfterConnect(
  client: GameClient,
  lobbyId: string,
  isCancelled: () => boolean,
  onError: (message: string) => void
): Promise<void> {
  try {
    await client.join(lobbyId);
  } catch (err) {
    if (isCancelled()) return;
    if (isUnauthorizedError(err)) {
      notifyUnauthorized();
      return;
    }
    onError(errorMessage(err));
  }
}

/**
 * Owns the whole client-server session: connection lifetime, every hub event
 * and all hub invocations. Game pages only supply typed handlers for the
 * messages they care about.
 */
export function useGameSession<TStart, TRound, TMove = unknown>(
  lobbyId: string | null,
  handlers: GameSessionHandlers<TStart, TRound>
): GameSession<TMove> {
  const { token } = useAuth();
  const [state, setState] = useState<HubConnectionState>(
    HubConnectionState.Disconnected
  );
  const [error, setError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [chat, setChat] = useState<ChatMessageDto[]>([]);
  const [chatError, setChatError] = useState<string | null>(null);
  const [attempt, setAttempt] = useState(0);
  const clientRef = useRef<GameClient | null>(null);
  const handlersRef = useRef(handlers);
  handlersRef.current = handlers;

  useEffect(() => {
    if (!token || !lobbyId) {
      setState(HubConnectionState.Disconnected);
      setError(null);
      return;
    }

    const id = lobbyId;
    let cancelled = false;
    let startTimer: number | undefined;
    let joinTimer: number | undefined;
    let retries = 0;
    const client = new GameClient();
    clientRef.current = client;
    setState(client.state);
    setError(null);
    setActionError(null);
    setChat([]);
    setChatError(null);

    function scheduleJoin(delay = 0) {
      if (joinTimer !== undefined) window.clearTimeout(joinTimer);
      // Deferring also lets a StrictMode mount/unmount cycle cancel the join
      // before it reaches the server.
      joinTimer = window.setTimeout(() => {
        joinTimer = undefined;
        if (!cancelled) {
          void joinAfterConnect(client, id, () => cancelled, setActionError);
        }
      }, delay);
    }

    client.on<string>("JoinRejected", (reason) => {
      if (cancelled) return;
      // A previous connection with the same user may still be registered
      // during a fast reconnect or a dev StrictMode remount.
      if (RETRYABLE_REJECTIONS.has(reason) && retries < 3) {
        retries += 1;
        scheduleJoin(400);
        return;
      }
      handlersRef.current.onJoinRejected?.(reason);
    });
    client.on<LobbyStateDto>("LobbyUpdate", (lobby) => {
      if (!cancelled) handlersRef.current.onLobby?.(lobby);
    });
    client.on<LobbyClosedDto>("LobbyClosed", (payload) => {
      if (!cancelled) handlersRef.current.onLobbyClosed?.(payload);
    });
    client.on<TStart>("MatchStarted", (start) => {
      if (cancelled) return;
      setActionError(null);
      handlersRef.current.onMatchStarted(start);
    });
    client.on<TStart>("GameState", (next) => {
      if (cancelled) return;
      setActionError(null);
      handlersRef.current.onGameState?.(next);
    });
    client.on<KarasDrawStatusDto>("DrawStatus", (status) => {
      if (!cancelled) handlersRef.current.onDrawStatus?.(status);
    });
    client.on<TRound>("RoundResult", (result) => {
      if (!cancelled) handlersRef.current.onRoundResult?.(result);
    });
    client.on<number>("MatchEnded", (winner) => {
      if (!cancelled) handlersRef.current.onMatchEnded?.(winner);
    });
    client.on<DurniusStandingDto[]>("MatchStandings", (standings) => {
      if (!cancelled) handlersRef.current.onMatchStandings?.(standings);
    });
    client.on<ChatMessageDto>("ChatMessage", (message) => {
      if (cancelled) return;
      setChat((previous) => [...previous, message].slice(-CHAT_HISTORY_LIMIT));
    });
    client.on<string>("ChatRejected", (reason) => {
      if (!cancelled) setChatError(reason);
    });

    client.onReconnecting(() => {
      if (!cancelled) setState(HubConnectionState.Reconnecting);
    });
    client.onReconnected(() => {
      if (cancelled) return;
      setState(HubConnectionState.Connected);
      // A disconnected session is dropped server-side, so start over.
      const shouldRejoin = handlersRef.current.onReconnect?.() !== false;
      if (shouldRejoin) scheduleJoin(100);
    });
    client.onClose((closeError) => {
      if (cancelled) return;
      setState(HubConnectionState.Disconnected);
      if (closeError && isUnauthorizedError(closeError)) {
        notifyUnauthorized();
      } else if (closeError) {
        setError(`Connection lost: ${errorMessage(closeError)}`);
      }
    });

    // Like the join, defer start so a StrictMode remount never opens a
    // throwaway connection.
    startTimer = window.setTimeout(() => {
      startTimer = undefined;
      void client
        .start()
        .then(() => {
          if (cancelled) {
            void client.stop();
            return;
          }
          setState(HubConnectionState.Connected);
          scheduleJoin();
        })
        .catch((err: unknown) => {
          if (cancelled) return;
          if (isUnauthorizedError(err)) {
            notifyUnauthorized();
            return;
          }
          setError(errorMessage(err));
        });
    });

    return () => {
      cancelled = true;
      if (startTimer !== undefined) window.clearTimeout(startTimer);
      if (joinTimer !== undefined) window.clearTimeout(joinTimer);
      if (clientRef.current === client) clientRef.current = null;
      void client.stop();
    };
  }, [token, lobbyId, attempt]);

  async function invoke(action: (client: GameClient) => Promise<void>) {
    const client = clientRef.current;
    if (!client) {
      setActionError("Not connected.");
      return;
    }
    setActionError(null);
    try {
      await action(client);
    } catch (err) {
      if (isUnauthorizedError(err)) {
        notifyUnauthorized();
        return;
      }
      setActionError(errorMessage(err));
    }
  }

  async function sendChat(text: string) {
    const client = clientRef.current;
    if (!client) {
      setChatError("Not connected.");
      return;
    }
    setChatError(null);
    try {
      await client.sendChat(text);
    } catch (err) {
      if (isUnauthorizedError(err)) {
        notifyUnauthorized();
        return;
      }
      setChatError(errorMessage(err));
    }
  }

  return {
    state,
    connected: state === HubConnectionState.Connected,
    error,
    actionError,
    chat,
    chatError,
    join: () => {
      if (!lobbyId) {
        setActionError("No lobby selected.");
        return Promise.resolve();
      }
      return invoke((client) => client.join(lobbyId));
    },
    leave: () => invoke((client) => client.leave()),
    move: (move: TMove) => invoke((client) => client.move(move)),
    sendChat,
    retry: () => setAttempt((value) => value + 1),
  };
}
