# MQTT Handler Configuration

The MQTT handler supports randomly-generated traffic to a target MQTT broker that allow anonymous connections
with no encryption.  This handler has been tested against the `Mosquitto` Mqtt broker running under Rocky Linux.

The configuration does not support user/password connections or encrypted traffic.

The default port of 1883 supports unencrypted traffic.

```json
{
    "TimeLineHandlers": [
        {
            "HandlerType": "Mqtt",
            "HandlerArgs": {
                "target-ip": "<mqtt broker IP>",
                "target-port": 1883,
                "execution-probability": 100,
                "delay-jitter": 50,
                "publish-topic": "sensor",
                "subscribe-topic": "#",
                "enable-subscription": "true",
                "execution-time": 300000,
                "message-delay": 10000,
                "content-generation": "random"
            },
            "Initial": "",
            "UtcTimeOn": "0:0",
            "UtcTimeOff": "0:0",
            "Loop": true,
            "TimeLineEvents": []
        },
    ]
}
```

If `enable-subscription` is true, then the handler subscribes to the topic and prints out any received messages to the log.
A `subscribe-topic` of `#` subscribes to all topics.

The only option currently supported for `content-generation` is `random`.  The generated content is chosen from 
a fixed corpus that emulates sensor data.

The handler loops sending a message every `message-delay` milliseconds, and disconnects from the server after `execution-time` is
reached. It then reconnects to the server and starts again so as to include connects/disconnects from the server as part of the traffic.
