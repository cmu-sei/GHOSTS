# IRC Handler Configuration

The IRC handler supports randomly-generated traffic to a target IRC server that allow anonymous connections
with no encryption.  This handler has been tested against the `Unrealircd` IRC server running under Rocky Linux.

The configuration does not support user/password connections or encrypted traffic.

The default port of 6667 supports unencrypted traffic.

```json
{
    "TimeLineHandlers": [
      {
        "HandlerType": "Irc",
        "HandlerArgs": {
            "target-ip": "<irc server IP>",
            "target-port": 6667,
            "nickname": "<a nickname>",
            "execution-probability": 100,
            "delay-jitter": 50,
            "channelname": "#general",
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

The only option currently supported for `content-generation` is `random`.
Currently, random content is pulled from the corpus `config\blog-reply.csv`, which is the default value of the `ChatMessages` 
variable in the `config\application.json` file. If this default file ( `config\blog-reply.csv`) is not present or the file
bound to `ChatMessages` cannot be found, then random content is generated from a static builtin-in word list.

On connection to the IRC server, the handler joins the specified `channelname` using the nickname `nickname`.

The handler loops sending a message every `message-delay` milliseconds, and disconnects from the server after `execution-time` is
reached. It then reconnects to the server and starts again so as to include connects/disconnects from the server as part of the traffic.

