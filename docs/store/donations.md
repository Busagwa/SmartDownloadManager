# Donations: what the Store allows, and what we do

A user asked for a donate button. This records the policy answer and the design that follows from it, so the
question does not have to be researched again.

## What Microsoft requires (Store Policies 10.8)

Two different rules depending on what the donor receives:

| Donation | Required mechanism |
|---|---|
| Voluntary donation, **nothing in return** | Microsoft payment request API, **or a secure third-party purchase API**, declared in Partner Center during submission |
| Donation that **returns digital goods or services** - extra features, removing ads, a licence | **Microsoft Store in-product purchase API**, always |

A button that simply opens a browser to a donation page is neither of those, so it is a policy grey area even
though many apps do it. It is not worth risking a live listing for.

## What we do instead

- **Microsoft Store build: no donation UI at all.** It stays exactly what it is today - a free app with no
  commerce. That keeps the current certification valid and costs nothing.
- **Standalone build (GitHub installer): a "Support NovaDM" link in Settings**, hidden in the packaged build.
  This is deliberate: people who install from GitHub are the audience that wants to support the project, and
  the Store package stays clean. Implemented in `SettingsWindow` behind
  `PackagedProvisioning.IsPackaged`.
- **README and release notes** carry the donation links for anyone who looks.

No feature is ever gated behind a donation, which also keeps us clear of the second rule in the table.

## Does a donation make the account a "trader" (EU DSA)?

Not on its own. The Commercial Agents / DSA reasoning is about acting "for purposes relating to trade,
business, craft or profession", and the EU guidance on donations states that *"accepting donations without the
intention of making a profit should not be considered commercial activity"*.

What would change that: charging for the app, paid features, subscriptions, advertising, or selling support.
At that point the account must declare **trader** status, which requires a legal name, a public address and an
SMS-verifiable phone number - so it is a deliberate decision, not an accident.

**Decision recorded:** stay non-trader, keep donations voluntary and ungated, keep the Store build free of
commerce.

## If a donate button inside the Store build is ever wanted

Do it properly rather than with a link:

1. Register with a payment provider that offers a *purchase API* (not just a hosted page).
2. Declare it in Partner Center under the submission's payment details.
3. Keep it a pure donation - nothing digital in return.
4. Re-certify. That is a separate release, and worth its own notes.
