#!/bin/sh
# APP_BASEHREF (e.g. /ghosts) serves the app under that path, as Player's image does: index.html's <base href> becomes
# /ghosts/, and the files are linked under /ghosts so nginx serves them there. The ingress keeps the prefix.
set -e

src=/usr/share/nginx/html
basehref=`echo $APP_BASEHREF | sed -e s,^/*,, -e s,/*$,,`
if [ -n "$basehref" ]; then
  sed -i "s,base\ href=\"/[^\"]*\",base\ href=\"/$basehref/\"," $src/index.html
  dst=$src/$basehref
  mkdir -p `dirname $dst`
  # A restart finds the link already made
  [ -e $dst ] || ln -s $src $dst
  echo "Serving under /$basehref/"
fi
