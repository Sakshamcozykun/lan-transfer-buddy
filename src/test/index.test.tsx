import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import Index from "@/pages/Index";

describe("LAN Transfer Buddy landing page", () => {
  beforeEach(() => {
    window.localStorage.clear();
    document.documentElement.classList.remove("dark");
  });

  afterEach(() => {
    cleanup();
    document.documentElement.classList.remove("dark");
  });

  it("renders the hero, app mockup and main sections", () => {
    render(<Index />);

    expect(
      screen.getByRole("heading", { level: 1, name: /send files straight across\s*your own network/i }),
    ).toBeInTheDocument();
    expect(screen.getAllByText("Nearby devices").length).toBeGreaterThan(0);
    expect(screen.getByText("Incoming file")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: /three looks\. same engine on your phone/i })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Clean" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Paper LCD" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Dot Matrix" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: /small app, careful engineering/i })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: /five steps, one connection each way/i })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: /download and run in under a minute/i })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: /for developers/i })).toBeInTheDocument();
    expect(screen.getByText(/verified over real sockets/i)).toBeInTheDocument();
  });

  it("links to the latest GitHub Release downloads", () => {
    render(<Index />);

    const installerLinks = screen.getAllByRole("link", { name: /download installer/i });
    expect(installerLinks.length).toBeGreaterThan(0);
    installerLinks.forEach((link) => {
      expect(link).toHaveAttribute(
        "href",
        "https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-Setup.exe",
      );
    });

    const portableLink = screen.getByRole("link", { name: /download portable exe/i });
    expect(portableLink).toHaveAttribute(
      "href",
      "https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransfer.exe",
    );

    const androidLinks = screen.getAllByRole("link", { name: /android apk/i });
    expect(androidLinks.length).toBeGreaterThanOrEqual(3);
    androidLinks.forEach((link) => {
      expect(link).toHaveAttribute(
        "href",
        "https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/LanTransferBuddy-android.apk",
      );
    });

    const linuxLinks = screen.getAllByRole("link", { name: /linux cli/i });
    expect(linuxLinks.length).toBeGreaterThan(0);
    linuxLinks.forEach((link) => {
      expect(link).toHaveAttribute(
        "href",
        "https://github.com/Sakshamcozykun/lan-transfer-buddy/releases/latest/download/ltb-linux-x64",
      );
    });
  });

  it("toggles between light and dark mode from the taskbar tray", () => {
    render(<Index />);

    expect(document.documentElement.classList.contains("dark")).toBe(false);

    const toDark = screen.getByRole("button", { name: /switch to dark mode/i });
    fireEvent.click(toDark);

    expect(document.documentElement.classList.contains("dark")).toBe(true);
    expect(window.localStorage.getItem("lan-buddy-theme")).toBe("dark");

    const toLight = screen.getByRole("button", { name: /switch to light mode/i });
    fireEvent.click(toLight);

    expect(document.documentElement.classList.contains("dark")).toBe(false);
    expect(window.localStorage.getItem("lan-buddy-theme")).toBe("light");
  });

  it("restores a previously saved dark theme on mount", () => {
    window.localStorage.setItem("lan-buddy-theme", "dark");
    render(<Index />);

    expect(document.documentElement.classList.contains("dark")).toBe(true);
    expect(screen.getByRole("button", { name: /switch to light mode/i })).toBeInTheDocument();
  });
});
