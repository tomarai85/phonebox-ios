# DeskPane privacy policy

Last updated: 2026-11-30.

DeskPane is an iPhone app built from the PhoneBox iOS client ([ersinkoc/phonebox](https://github.com/ersinkoc/phonebox), MIT License). It collects no personal data. It has no account, no analytics, no ads and no server of its own.

- Apart from the widgets listed below, the app connects only to the computer you pair it with, over your local network, Tailscale or USB. The pairing token is kept in the iPhone's Keychain.
- The app sends the iPhone's battery level, charging state and panel size to the paired computer, so the agent can show the phone's battery and fit the panel. Taps and commands you make on the panel also go to that computer.
- The camera is used only to scan the pairing QR code. No image is saved or sent.
- Some widgets fetch public data directly from their services: weather and air quality from Open-Meteo (for the coordinates set in the agent's settings), Hacker News, Frankfurter (currency rates) and CoinGecko (crypto prices). An image widget loads the address you enter. If a direct request fails, the same request goes through your own computer's agent.
- What the PhoneBox agent on your computer reads, and where it connects, is in [PRIVACY.md](PRIVACY.md).
- TestFlight shares crash reports and any feedback you send with the developer, under Apple's TestFlight terms.

Questions: open an issue at https://github.com/tomarai85/phonebox-ios/issues.
