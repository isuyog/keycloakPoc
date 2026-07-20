# Keycloak vs. Zitadel on Azure: Container Apps or AKS?

This note answers one practical question: **once we take our identity provider to production
on Azure, should it run on Azure Container Apps (ACA) or Azure Kubernetes Service (AKS) —
and does the answer change depending on whether we're running Keycloak or Zitadel?**

The short version: it comes down to one design choice each product made — does the server
remember who's logged in **in its own memory**, or does it always go **back to the
database** to check? That one choice decides everything below.

---

## Part 1: Keycloak

### How Keycloak actually works

When someone logs in, Keycloak needs to remember that fact so it doesn't ask them to log
in again on their next click. Keycloak's default design keeps that "who's logged in"
information **in the server's own memory** — not the database — because checking memory is
much faster than querying a database on every single request.

That's fine when there's only one Keycloak server. The moment you run **more than one**
(which you need to for reliability and capacity), there's a problem: server A doesn't
automatically know what server B knows. So Keycloak makes the servers **talk to each other
directly**, constantly, over a private connection, to keep everyone's memory in sync. Think
of it as employees who don't write anything down — they just keep leaning over and telling
each other what's going on.

That direct, private conversation needs two specific things to work: a way for each
server to be reached individually (its own address), and a couple of specific network
ports open between them. This is not a small configuration detail — it's a hard
requirement, built into how Keycloak clusters.

### Why this doesn't work well on Azure Container Apps

Azure Container Apps was built for a different, more common situation: many copies of an
app that never need to talk to each other, only to the outside world. Because of that, it
gives you **one shared front door** for a whole app — one IP address, one web address —
and every copy sits behind it. If server A needs to reach server B specifically, it can't:
there's no individual address for B, only for "the app" as a whole. Requests get handed to
whichever copy happens to be free.

So it's not that Container Apps is poorly built — it just wasn't designed for the "servers
constantly whispering to each other" pattern, and Keycloak's clustering is exactly that
pattern.

**When Container Apps is still a fine choice for Keycloak:** if you're only ever running a
**single** Keycloak instance — no clustering, nothing to sync — there's nothing to break.
This is a reasonable choice for smaller, lower-stakes deployments where a brief restart
now and then is acceptable.

**When it's not a good choice:** as soon as you need **more than one** Keycloak instance
running at once for reliability or capacity — which is the normal expectation for a
production identity provider — the "whisper channel" requirement kicks in, and Container
Apps has no way to provide it. Adding more copies doesn't fix this; it's actually what
triggers the problem in the first place.

**Worth being fair about:** the other concerns people usually raise about running Keycloak
in production — the database needing to handle real load, the app needing a fast
connection to that database, and upgrades needing to be done carefully — are all things
**Container Apps handles perfectly well**, same as any other Azure compute option. The
*only* piece it genuinely can't do is the direct server-to-server whisper channel.

### Why AKS solves it

Real Kubernetes (which is what AKS gives you) hands out an **individual, private address to
every single replica** automatically — there's no shared front door hiding them from each
other. On top of that, Kubernetes has a specific, standard feature for exactly this kind of
need: it lets you give each replica a stable, predictable name (like `keycloak-0`,
`keycloak-1`, `keycloak-2`) so one server can look up and connect to *that exact one*, not
just whichever one happens to answer.

That's the literal capability Keycloak's clustering was built assuming would exist — and
it's why Keycloak's own team publishes official automation (an "Operator") that only works
on Kubernetes. It's not that AKS is generally more powerful; it's that AKS happens to offer
the one specific thing Keycloak's default design requires. ([Keycloak: Configuring
distributed caches](https://www.keycloak.org/server/caching) · [Kubernetes: Headless
Services](https://kubernetes.io/docs/concepts/services-networking/service/#headless-services))

### Can this requirement be avoided?

Yes, technically — Keycloak also documents an alternative setup where it gives up the
in-memory shortcut entirely and always checks the database instead, the same way Zitadel
does by default (more on that below). But Keycloak itself labels that setup
**experimental** and warns it roughly doubles database load. It's not something to build a
production identity system on top of today. In practice, if Container Apps is a hard
requirement, the more sensible fix isn't to force Keycloak into an unfinished mode — it's
to either accept a single instance, or use a product that was designed around the
database-only approach from day one. ([Keycloak: High availability
overview](https://www.keycloak.org/high-availability/introduction))

---

## Part 2: Zitadel

### How Zitadel actually works

Zitadel made the opposite design choice. It never keeps "who's logged in" in a server's own
memory — every single server, every single time, checks the **database** directly. Nobody
whispers to anybody. Every server behaves like it's the only one running, and they all just
happen to be reading and writing the same shared notebook.

### Why this fits Azure Container Apps well

Because Zitadel servers never need to talk to each other, they never need the thing
Container Apps can't provide. Each replica just needs an ordinary connection to the
database — which every platform, including Container Apps, supports without any special
setup. You can add, remove, or restart replicas freely; nothing needs to stay in sync
between them, because nothing was ever kept in memory to lose.

This is close to the exact situation Container Apps was designed for, so it's a genuinely
good fit — not a workaround.

### What about AKS for Zitadel?

AKS still works fine for Zitadel — Zitadel's own documentation recommends running it on
some kind of orchestrator like Kubernetes, and Zitadel even publishes an official Helm
chart for it. But the reason is different from Keycloak's: it's about convenience
(automatic restarts, easier scaling, one consistent way to manage it) rather than a
technical requirement. Zitadel doesn't *need* Kubernetes' private-addressing feature the
way Keycloak does — it would run correctly on Container Apps just as well. ([Zitadel:
Deployment overview](https://zitadel.com/docs/self-hosting/deploy/overview) · [Zitadel:
Production guidance](https://zitadel.com/docs/self-hosting/manage/production))

### The other production concerns, for Zitadel

Database load is actually a slightly bigger consideration for Zitadel than for Keycloak,
precisely because *everything* goes through the database, all the time — there's no
in-memory shortcut easing that load. So sizing the database properly, and keeping it close
(same region) to wherever Zitadel runs, matters just as much here as anywhere else. This
isn't a Container-Apps-specific issue though — it applies no matter which platform you
choose.

---

## The specific concerns we raised, one by one

This is where we walk through the exact concerns that came up earlier, and for each one:
what actually causes it, where it bites you on ACA, and how AKS changes the picture. A
couple of these turn out to be "platform-independent" — things you'd deal with no matter
where you deploy — and it's worth being honest about which ones those are.

### 1. Servers falling out of sync (Infinispan cache, session/token replication)

**The concern:** when Keycloak nodes share session data, that sharing itself costs
network traffic and memory, and if the nodes can't discover each other properly, they
drift out of sync — users get logged out or re-prompted unexpectedly.

**On ACA:** this isn't a "tuning" problem, it's a "the feature can't switch on" problem.
Without individual, reachable addresses for each replica, the discovery step (JGroups/
`JDBC_PING`) never completes correctly — so this isn't a risk you manage carefully, it's a
wall you hit immediately if you try to run more than one instance. ([Azure Container
Apps: Networking](https://learn.microsoft.com/en-us/azure/container-apps/networking) —
confirms only one shared IP/proxy per app, no per-replica addressing.)

**On AKS:** because each replica has its own stable address, discovery works the way
Keycloak expects, and the official Keycloak Operator configures it correctly out of the
box. Note the honest caveat: the underlying cost of replication (extra network traffic,
extra memory) doesn't disappear on AKS — that's the built-in price of clustering itself,
on any platform. What AKS fixes is *making clustering possible and correctly wired at
all*, not making replication free. ([Keycloak: Configuring distributed
caches](https://www.keycloak.org/server/caching) — documents the required ports (7800 /
~57800) and the `JDBC_PING` discovery mechanism.)

**Zitadel:** doesn't apply. There's no session cache to replicate, so there's nothing to
fall out of sync.

### 2. Database contention and "cache stampede" on startup

**The concern:** all nodes ultimately write to one database, so heavy simultaneous
traffic can cause lock waits — and when a brand-new node starts with an empty cache, it
can hit the database hard trying to fill that cache all at once.

**This one is mostly platform-independent.** Both ACA and AKS put you in front of the
same database, so ordinary contention under heavy login traffic is a database-sizing
question, not a container-platform question — a properly sized, managed database (Azure
Database for PostgreSQL Flexible Server) with sensible connection pooling handles it the
same way regardless of where the containers run.

**Where AKS does help slightly:** the "cache stampede on startup" half of this concern is
about *multiple nodes starting at once*. AKS's StatefulSets start replicas one at a time,
in order, by default — so a new node isn't racing three other new nodes to fill an empty
cache simultaneously. ACA's replica scale-out has no such ordering guarantee. It's a minor
point, not a structural blocker, but it's a real, small edge in AKS's favor. ([Kubernetes:
StatefulSets — ordered, graceful deployment and
scaling](https://kubernetes.io/docs/concepts/workloads/controllers/statefulset/))

**Zitadel:** since there's no cache to warm up, there's no "stampede" case at all —
every request just reads the database directly, so this concern reduces purely to
"size the database properly," same as above.

### 3. Network latency between nodes / split-brain

**The concern:** Keycloak's synchronous cache replication wants a fast connection between
nodes (rule of thumb: well under 10ms round-trip), and if the network splits mid-cluster,
both halves might try to run independently and disagree with each other.

**On ACA:** this concern doesn't really get a chance to appear, because — as covered
above — you can't run true multi-node clustering on ACA in the first place. No cluster,
no split-brain.

**On AKS:** this becomes real, and the fix is the same one Keycloak's own documentation
recommends: keep all cluster nodes in **one region** (and ideally one Kubernetes cluster),
rather than spreading them across distant locations. Keycloak explicitly treats
"multiple regions" as a separate, harder architecture (their "multi-cluster" designs) —
not something you back into by accident. As long as nodes stay close together, this risk
stays low. ([Keycloak: High availability overview](https://www.keycloak.org/high-availability/introduction) —
distinguishes single-cluster from multi-cluster architectures; note the specific
"under 10ms" latency figure is common operational guidance for synchronous cache
replication generally, not a number pulled from this exact page.)

**Zitadel:** no direct node-to-node replication, so no split-brain risk between
app instances. (The database itself can have its own replication/failover story, but
that's a database concern, identical for both products.)

### 4. Upgrades and rolling restarts

**The concern:** restarting nodes carelessly during an upgrade can disrupt the cluster
(if a node's identity/position is lost mid-restart), and mixing data cached under an old
version with a new version can cause subtle bugs.

**On ACA:** replicas are treated as interchangeable, disposable copies — there's no
concept of "this specific replica's identity must be preserved across a restart." For a
stateless app that's a feature; for Keycloak's clustered nodes it removes a safety net
you'd actually want.

**On AKS:** StatefulSets (paired with the Keycloak Operator) preserve each pod's identity
and restart nodes in a controlled order, one at a time — which is exactly what avoids the
"cluster topology got disrupted mid-upgrade" failure mode.

**Zitadel:** because nodes are stateless and interchangeable by design, there's no
identity to preserve — an ordinary rolling restart, on either platform, is safe.

### Why this pushes people toward paid support (Red Hat) — and why that's mostly a Keycloak-specific tax

Everything above — tuning cache timeouts, correctly sizing node counts, diagnosing a
cluster that's gone unhealthy under load, keeping custom plugins working across
version upgrades — is specialized, Infinispan-specific expertise. That's the real reason
companies running Keycloak at serious scale often buy a support contract: it's not that
Keycloak is unreliable, it's that clustering it correctly requires knowledge most teams
don't have lying around, and getting it wrong fails quietly (a slow login, a random
logout) rather than loudly.

**This is largely a Keycloak-specific cost.** Zitadel's simpler, database-only design
doesn't have an Infinispan layer to tune in the first place — so this particular category
of "we need expert help to run this safely" mostly evaporates, in exchange for the
database carrying more of the day-to-day load, as covered earlier.

---

## Bottom line

| | Keycloak | Zitadel |
|---|---|---|
| **Default behavior** | Remembers logins in server memory, syncs directly between servers | Always checks the shared database, no server-to-server talk |
| **What breaks on Container Apps** | The server-to-server sync — no way to reach one specific replica | Nothing — there's no server-to-server sync to break |
| **Container Apps: good choice?** | Only for a single instance; not for a properly clustered production setup | Yes, a genuinely good fit |
| **Why AKS helps** | Gives every replica its own reachable address, which clustering needs | Not strictly required, just operationally convenient (official Helm chart) |
| **Database/network/upgrade concerns** | Real, but handled equally well by either platform — not the deciding factor | Real (arguably more central), but also handled equally well by either platform |

**In one sentence:** if we go to production with Keycloak clustered for real reliability,
AKS is the platform that actually supports it, and Container Apps structurally can't;
if we go with Zitadel, both platforms work, and Container Apps is arguably the simpler
choice to operate.

---

## References (checked directly, not taken on faith)

- [Keycloak — Configuring distributed caches](https://www.keycloak.org/server/caching) —
  the required cluster ports (7800 / ~57800), the `JDBC_PING` discovery default, and the
  requirement for direct pod-to-pod traffic.
- [Keycloak — High availability overview](https://www.keycloak.org/high-availability/introduction) —
  single-cluster vs. multi-cluster architectures, and why spreading nodes across regions
  is treated as a separate, harder design.
- [Keycloak — Guides index](https://www.keycloak.org/guides) — confirms the dedicated
  "High Availability" and "Operator" documentation sections exist as first-class topics.
- [Zitadel — Self-hosting deployment overview](https://zitadel.com/docs/self-hosting/deploy/overview) —
  stateless design, supported deployment targets (Docker Compose, Kubernetes).
- [Zitadel — Production guidance](https://zitadel.com/docs/self-hosting/manage/production) —
  explicit "no inter-instance direct communication" statement, database-only coordination,
  recommended HA cluster sizing.
- [Microsoft Learn — Networking in an Azure Container Apps environment](https://learn.microsoft.com/en-us/azure/container-apps/networking) —
  confirms one shared IP/ingress per app, the shared edge proxy, and session affinity as
  an opt-in feature (proving replicas aren't individually addressable by default).
- [Kubernetes — Service, headless Services](https://kubernetes.io/docs/concepts/services-networking/service/#headless-services) —
  every pod gets its own IP; headless Services return individual pod addresses instead of
  load-balancing.
- [Kubernetes — StatefulSets](https://kubernetes.io/docs/concepts/workloads/controllers/statefulset/) —
  stable per-pod identity, and ordered/sequential pod creation and scaling by default.

One honest gap: a specific Keycloak page giving an exact network-latency number for
cluster nodes (e.g. the commonly cited "under 10ms" figure) returned a 404 when checked
directly, so that particular number is presented above as general operational guidance,
not a claim verified against an official Keycloak page.
