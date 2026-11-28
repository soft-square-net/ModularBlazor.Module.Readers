# The bridge to the cloud

[العربية](bridge.ar.md)

Module.Readers publishes its `readers.*` events through the platform's outbox to the **on-prem** RabbitMQ broker, on the
platform's topic exchange `integration`, with the event type as the routing key. The broker, not the module, carries
them to the cloud. Traffic goes one way, and the connection is opened from on-prem: the cloud needs no way in.

```
on-prem broker: integration ─► readers-bridge (queue) ─ shovel ─► cloud broker: readers ─► readers-api (queue)
```

The Readers service repository has the cloud side and a complete two-broker example (`playground/bridge-setup.sh`).

## Two rules

1. **The shovel reads from a durable queue, never from the exchange.** A shovel that reads from an exchange uses a
   temporary queue, and loses everything published while the link is down.
2. **Both queues must exist before the first event.** A broker drops a message that no queue is bound for. If events
   were published too early, save the site settings again and run a **Resync**.

## Steps

### 1. The cloud broker

Start the Readers service once: it declares the exchange `readers` (topic) and the queue `readers-api`, bound with
`readers.#` and its dead-letter arguments. Then create a user for the bridge that may only publish to `readers`.

### 2. The on-prem queue

The platform declares `integration` as a durable topic exchange. Add a durable queue bound to it. With `rabbitmqadmin`:

```powershell
rabbitmqadmin declare queue --name readers-bridge --durable true
```

```powershell
rabbitmqadmin declare binding --source integration --destination-type queue --destination readers-bridge --routing-key "readers.#"
```

Only `readers.#` is bound. No other event of the newsroom reaches this queue.

### 3. The shovel, on the on-prem broker

```powershell
rabbitmq-plugins enable rabbitmq_shovel rabbitmq_shovel_management
```

Add a dynamic shovel, in the management UI (**Admin → Shovel Management**) or as the parameter
`shovel/%2F/readers-bridge`, with this value:

```json
{
  "src-protocol": "amqp091",
  "src-uri": "amqp://",
  "src-queue": "readers-bridge",
  "dest-protocol": "amqp091",
  "dest-uri": "amqps://BRIDGE_USER:BRIDGE_PASSWORD@cloud-broker.example.com:5671",
  "dest-exchange": "readers",
  "ack-mode": "on-confirm",
  "reconnect-delay": 5
}
```

With `on-confirm`, a message leaves the on-prem queue only after the cloud broker confirmed it. Without
`dest-exchange-key`, the shovel keeps the routing key. Use `amqps://` between sites. The password lives in the on-prem
broker's configuration, not in any repository.

## Watching it

- `readers-bridge` should stay near zero. A growing queue means the link is down; nothing is lost while it is durable
  and the disk holds. Set an alert on its length.
- The shovel's state is on **Admin → Shovel Status**.
- A message the service can never apply goes to its dead-letter queue (`readers-api.dead`).

## Without a shovel (a single site, or local work)

The service can bind the on-prem broker's exchange itself: set `Readers:Ingest:Exchange` to `integration` in the
**service's** configuration, and give it that broker's connection string. This needs a connection **from** the service
**to** the on-prem broker, so use it only where both are in the same trusted network.

## After an outage of the cloud side

Messages wait in `readers-bridge`. If the cloud lost data (a new database, a deleted queue), save the site settings
again, then run a **Resync** on the Export page: every published post is sent again with a newer version. A new, empty
database needs nothing else. If the cloud was **restored from a backup**, it may still show posts that were removed
after the backup. A resync does not repeat removals: use **Export again** on each of those posts, which sends the
removal again.
