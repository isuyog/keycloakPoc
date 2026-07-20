# Deployment Platform Comparison: Azure Container Apps vs. AKS — for Keycloak and Zitadel

This document exists to answer one practical question the POC raised but didn't test:
**if this identity provider goes to production on Azure, which container platform should it run on, and does the answer change if we pick Zitadel instead of Keycloak?**

Nothing in this document was tested by the POC itself (the POC runs a single Keycloak
instance in dev mode via Aspire — see [`ARCHITECTURE-WALKTHROUGH.md`](ARCHITECTURE-WALKTHROUGH.md)).
Everything below is derived from Keycloak's and Zitadel's official documentation, read and
verified directly against source pages (linked throughout), not from general impressions.

---

## 1. Why this question even matters: two different architectures

The whole comparison hinges on one architectural fact: **Keycloak and Zitadel solve
"multiple servers, one shared login state" in fundamentally different ways.**

### 1.1 Keycloak: stateful, clustered nodes

Keycloak keeps a lot of session data **in memory**, replicated live across every running
instance, using an embedded caching engine called **Infinispan**. When you run more than
one Keycloak instance, they don't just independently read/write a shared database — they
also **talk directly to each other**, continuously, to keep each node's in-memory picture
of "who's logged in" consistent.

This direct node-to-node conversation needs:
- A **discovery mechanism** so nodes can find each other. Keycloak's modern default is
  `JDBC_PING` — nodes advertise themselves via rows in the shared database — but the
  actual cluster *traffic* (not just discovery) still flows node-to-node, not through the database.
  ([`keycloak.org/server/caching`](https://www.keycloak.org/server/caching))
- **Two specific TCP ports open between every node**:
  - **Port 7800** — the main cluster/unicast data channel (`cache-embedded-network-bind-port`)
  - **Port ~57800** — failure detection (`FD_SOCK2` protocol, `jgroups.fd.port-offset`,
    default offset 50000 above the bind port)
- This is **not routed through your load balancer or ingress**. It's direct
  container-to-container (in Kubernetes terms, pod-to-pod) traffic on a private channel.
  The docs are explicit that even under a service mesh like Istio, you need "direct mTLS
  communication between the Keycloak Pods" — i.e. the mesh must not intermediate this traffic
  away.

Keycloak also documents an alternative, newer architecture ("multi-cluster v2") that
**drops the Infinispan mesh entirely** and pushes all session reads/writes to the database
instead — trading the special-ports requirement for roughly double the database CPU and
write I/O. It's explicitly labeled **experimental**.
([`keycloak.org/high-availability/introduction`](https://www.keycloak.org/high-availability/introduction))

### 1.2 Zitadel: stateless nodes, database-only coordination

Zitadel takes the opposite design stance from the start: **every Zitadel instance is
stateless**, and the *only* thing instances share is the Postgres database. There is no
equivalent of Infinispan, no special cluster ports, and no direct node-to-node traffic at all.

From Zitadel's own production guidance: it recommends "running ZITADEL highly available
using an orchestrator that schedules ZITADEL on multiple servers, like Kubernetes" — but
that recommendation is about **operational convenience** (auto-restart, rolling updates,
autoscaling), not because the nodes need to find or talk to each other. Any container
orchestrator that can run N stateless replicas behind a load balancer works, in principle.
([`zitadel.com/docs/self-hosting/manage/production`](https://zitadel.com/docs/self-hosting/manage/production))

**This one design difference is the whole reason the two platforms fare differently below.**

---

## 2. Azure Container Apps (ACA) — what it is and why it's built the way it is

### 2.1 What ACA is

Azure Container Apps is Microsoft's "serverless containers" offering: you give it a
container image, and it handles running it, scaling it up/down (including to zero), and
putting a load balancer / ingress in front of it. Under the hood it's built on Kubernetes
and KEDA, but **that layer is hidden from you** — you don't get a `kubectl` into the
cluster, you don't manage nodes, and you don't get raw Kubernetes Service objects.

### 2.2 Why it's built that way

ACA's target use case is stateless, HTTP-driven microservices and event-driven workloads —
things like APIs, background job processors, and web front ends — where the operational
model is "many independent replicas of the same thing," each replica is disposable, and
replicas never need to know about each other. For that class of app, hiding Kubernetes is
a genuine simplification: you stop thinking about node pools, Services, Ingress objects,
and networking, and just think about "my container" and "how many copies."

The consequence of that design choice: **ACA exposes exactly one ingress path per
container app** (with some support for additional TCP ports via ingress config, but this
is still routed through ACA's ingress layer, not a raw private network you control). There
is no first-class concept of "let replica A dial replica B directly on an arbitrary port,
bypassing ingress" — because in ACA's target use case, that need never comes up.

### 2.3 Is it a good fit for Keycloak?

**Not for Keycloak's standard clustering architecture — this is a real, structural mismatch, not a tuning problem.**

Keycloak's clustering requires exactly the thing ACA doesn't give you: direct
container-to-container traffic on private ports (7800 / ~57800), invisible to and
unmediated by the ingress layer. On raw Kubernetes this is a normal `ClusterIP` Service
and a few firewall rules. On ACA, you don't have the primitive to build that cleanly.

What you *can* do on ACA, with real trade-offs:
- **Use Keycloak's experimental "database-only sessions" architecture** (multi-cluster v2
  style) instead of the standard Infinispan clustering. This sidesteps the port problem
  entirely, because coordination happens through the database, same as Zitadel. Cost: up
  to ~2x database CPU/write load, and it's not yet a fully hardened Keycloak feature.
- **Pin replica count and disable scale-to-zero**, since Keycloak's cluster membership
  doesn't like nodes appearing/disappearing under autoscaling churn — this helps stability
  but doesn't solve the ports problem, it just avoids making it worse.
- **Accept single-instance Keycloak on ACA** (no clustering at all) for lower-stakes/lower-traffic
  deployments — legitimate, but then you've given up the "no downtime during restarts /
  scale-out for more capacity" benefits that were the point of clustering in the first place.

**Verdict for Keycloak on ACA: workable only with the experimental database-only session
architecture, or by giving up clustering altogether. Not recommended for a deployment that
needs to be both highly available and well-supported.**

### 2.4 Is it a good fit for Zitadel?

**Yes — this is close to the ideal use case for ACA.** Because Zitadel replicas never
need to talk to each other directly, ACA's "one ingress path, N disposable stateless
replicas, autoscale freely, no special networking" model maps onto Zitadel's actual
architecture with no gaps. Scale-to-zero is even safe here in a way it isn't for
Keycloak, since there's no cluster membership to disrupt.

**Verdict for Zitadel on ACA: good fit, no structural workarounds needed.**

---

## 3. AKS (Azure Kubernetes Service) — what it is and why it's a good choice

### 3.1 What AKS is

AKS is managed, standard Kubernetes: you get real `Node` objects, real `Service` and
`Deployment`/`StatefulSet` objects, real control over networking (Services, NetworkPolicies,
arbitrary ports), and access to the whole Kubernetes ecosystem of tooling — including
vendor-published Operators.

### 3.2 Why it's a good fit for Keycloak specifically

Two concrete reasons, not just "it's more powerful in general":

1. **It gives you the actual networking primitive Keycloak's clustering needs.** A
   Kubernetes `Service` can expose arbitrary ports (7800, 57800) between pods on a private
   ClusterIP, with no ingress involved — exactly what Infinispan's cluster protocol wants.
   This isn't a workaround on Kubernetes; it's the normal, first-class way Kubernetes apps
   talk to each other.
2. **Keycloak's own team publishes and maintains an official Kubernetes Operator**
   ([`keycloak.org` Operator guide](https://www.keycloak.org/guides)) that automates the
   painful parts: safe rolling upgrades (no old/new version cluster mixing), correct
   Infinispan configuration, health checks, and integration with the `JDBC_PING` discovery
   default. This tooling **only targets Kubernetes** — there is no equivalent Operator for
   ACA — so choosing AKS gets you Keycloak's own vendor-supported automation "for free,"
   while ACA leaves you to hand-roll the equivalent.

Because the standard single-cluster HA architecture is the one Keycloak documents most
thoroughly, has the most real-world deployments, and is the one the Operator is built
around, **AKS is where you get the well-trodden path with the fewest surprises.**

### 3.3 Is AKS also a good choice for Zitadel?

Yes, but for a different reason: not because Zitadel *needs* Kubernetes-specific
networking (it doesn't — it's stateless), but because Zitadel's own docs recommend an
orchestrator like Kubernetes for the **operational** benefits (rolling deploys, health-check-driven
restarts, horizontal autoscaling, and Zitadel publishes an official Helm chart for it).
Zitadel would run equally correctly on ACA or AKS from an architecture standpoint; AKS is
simply the path with more first-party tooling (the Helm chart) and is consistent if you're
already running other workloads there.

---

## 4. Side-by-side comparison

| | **Keycloak** | **Zitadel** |
|---|---|---|
| **Session/state model** | Stateful — in-memory, replicated via Infinispan | Stateless — no in-memory session cache, DB is the only shared state |
| **Node-to-node traffic required?** | **Yes** — direct traffic on ports 7800 / ~57800 | **No** — nodes never talk to each other directly |
| **Discovery mechanism** | `JDBC_PING` (via DB) for finding peers, but actual cluster traffic is still node-to-node | None needed — no peer concept |
| **Database role** | Persistent storage + (optionally, in the experimental architecture) session storage | Persistent storage **and** the sole coordination mechanism, always |
| **Official Kubernetes Operator?** | Yes — first-party, automates upgrades/config | No Operator; official **Helm chart** instead |
| **Scale-to-zero safe?** | No — disrupts cluster membership | Yes — no membership to disrupt |
| **Fit on Azure Container Apps** | Poor for standard architecture; workable only via experimental DB-only session mode, or by forgoing clustering | Good — matches ACA's stateless-replica model directly |
| **Fit on AKS** | Strong — native networking primitives + official Operator support this architecture directly | Strong — works well, mainly for operational tooling (Helm chart) rather than architectural necessity |
| **Where the "well-trodden path" is** | AKS, clearly | Either platform is reasonable; AKS if already standardized there |

---

## 5. Recommendation

- **If the production identity provider is Keycloak:** deploy on **AKS**, using the
  official Keycloak Operator, with the standard single-cluster HA architecture (Infinispan
  clustering, `JDBC_PING` discovery, database on Azure Database for PostgreSQL Flexible
  Server, everything in one region/VNet). Treat Azure Container Apps as viable only for a
  non-HA, single-instance, lower-stakes deployment, or as an experiment with Keycloak's
  not-yet-hardened database-only session architecture — not as the default choice for a
  production identity provider serving real login traffic.

- **If the production identity provider is Zitadel:** **either AKS or Azure Container
  Apps work architecturally**, because Zitadel's stateless design doesn't have the
  pod-to-pod requirement that constrains Keycloak. Azure Container Apps is a reasonable
  default here specifically *because* it's simpler to operate and Zitadel was designed to
  fit that shape. Choose AKS instead only if you want to standardize on one platform across
  workloads, or want to use Zitadel's official Helm chart.

- **The one architectural fact that drives this whole comparison:** Keycloak replicas
  need to talk to *each other*; Zitadel replicas only need to talk to the *database*. Every
  difference in platform fit above is a downstream consequence of that single design choice.

---

## 6. Sources

- [`keycloak.org/guides`](https://www.keycloak.org/guides) — guide index, confirms the
  dedicated "High Availability" and "Operator" sections exist
- [`keycloak.org/high-availability/introduction`](https://www.keycloak.org/high-availability/introduction) —
  single-cluster / multi-cluster v1 / multi-cluster v2 architecture comparison
- [`keycloak.org/server/caching`](https://www.keycloak.org/server/caching) — concrete
  clustering configuration: ports 7800/57800, `JDBC_PING` default, direct pod-to-pod
  requirement, service-mesh mTLS note
- [`zitadel.com/docs/self-hosting/deploy/overview`](https://zitadel.com/docs/self-hosting/deploy/overview) —
  deployment options, stateless design, Kubernetes/Helm recommendation
- [`zitadel.com/docs/self-hosting/manage/production`](https://zitadel.com/docs/self-hosting/manage/production) —
  production database config, HA cluster sizing (3 nodes / 4 CPU / 16GB baseline), explicit
  "no inter-instance direct communication" statement
