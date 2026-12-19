import { Link, NavLink, Outlet, useLocation } from "react-router-dom";
import { useEffect } from "react";
import { useAuth } from "../auth/AuthContext";
import GoldDisplay from "./GoldDisplay";
import { loadEquippedSkin } from "../lib/skins";

/** App shell for authenticated pages: top bar, navigation and user menu. */
export default function Layout() {
  const { username, logout } = useAuth();
  const location = useLocation();
  const inGame =
    location.pathname === "/karas" || location.pathname === "/durnius";

  // Pull the equipped skin once so cards are painted correctly everywhere,
  // not only after a visit to the shop.
  useEffect(() => {
    void loadEquippedSkin();
  }, []);

  return (
    <div className="shell">
      <header className="topbar">
        <div className="topbar-inner">
          {inGame ? (
            <div className="brand" aria-label="Durnius">
              <span className="brand-suit" aria-hidden="true">
                ♠
              </span>
              <span className="brand-name">Durnius</span>
            </div>
          ) : (
            <Link to="/lobby" className="brand" aria-label="Durnius — lobby">
              <span className="brand-suit" aria-hidden="true">
                ♠
              </span>
              <span className="brand-name">Durnius</span>
            </Link>
          )}
          {!inGame && (
            <nav className="topnav" aria-label="Main">
              <NavLink to="/lobby">Lobby</NavLink>
              <NavLink to="/shop">Shop</NavLink>
              <NavLink to="/account">Account</NavLink>
            </nav>
          )}
          <div className="topbar-user">
            <GoldDisplay />
            {username && (
              <span className="user-chip">
                <span className="avatar" aria-hidden="true">
                  {username.charAt(0).toUpperCase()}
                </span>
                <span className="user-name">{username}</span>
              </span>
            )}
            {!inGame && (
              <button
                type="button"
                className="btn btn-ghost btn-sm"
                onClick={logout}
              >
                Log out
              </button>
            )}
          </div>
        </div>
      </header>
      <main className="page">
        <Outlet />
      </main>
    </div>
  );
}
