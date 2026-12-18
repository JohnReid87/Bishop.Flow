# The line to add to deploy-from-ci.sh's case statement on the server (the script is kept in the
# bishop.homes repository's deploy/ folder), so the Wafl deploy key can only restart wafl-sync:
    wafl)   image=ghcr.io/johnreid-dev/wafl-sync:latest;    tag=wafl-sync:latest; service=wafl-sync ;;
# And its key in ~/.ssh/authorized_keys:
#   restrict,command="/home/fotm/bin/deploy-from-ci.sh wafl" ssh-ed25519 AAAA... wafl-deploy
