#!/bin/bash
# 数据面 011 函数逐个探活。
#
# 为什么要有这个脚本：PGRST202 有两种完全不同的含义，看 message 里的参数表就能分开：
#   「函数真不在 cache 里」 vs 「body 的键名/键集和函数参数对不上」。
# PostgREST 按**参数名精确匹配**选重载，多一个键、少一个键、驼峰写成下划线，都会 PGRST202。
# 所以探活必须一个函数一份正确的 body —— 拿同一个 body 打 20 个函数，必然 20 个 PGRST202。
#
# 用法：
#   SCHAT_CLOUD_KEY=wbpk_… bash cloud/probe_rpc.sh
#   SCHAT_CLOUD_KEY=… SCHAT_BASE=https://schat.app.workbuddy.host bash cloud/probe_rpc.sh
# 期望：20 行全是 200 + {"error": "请先登录"}（token 假值，业务层拒绝 = 函数已解析）。

set -u
K="${SCHAT_CLOUD_KEY:-}"
BASE="${SCHAT_BASE:-https://schat.app.workbuddy.host}"
[ -z "$K" ] && { echo "缺 SCHAT_CLOUD_KEY" >&2; exit 1; }

U="$BASE/.cloud/database/rest/rpc"
CJ=$(mktemp)
trap 'rm -f "$CJ"' EXIT

# 平台分享口令门：先换 __wb_rsc cookie，否则非 /.cloud 路径 403
curl -s -o /dev/null -c "$CJ" "$BASE/api?action=ping${SCHAT_SHARECODE:+&sharecode=$SCHAT_SHARECODE}"

bad=0
probe() {
  fn=$1; body=$2
  out=$(curl -s -w '|%{http_code}' -X POST "$U/$fn" \
    -H "x-wb-webapp-access-key: $K" -H 'Content-Type: application/json' -b "$CJ" -d "$body")
  code=${out##*|}; json=${out%|*}
  case "$json" in
    *PGRST202*) mark="✗ 未解析"; bad=$((bad+1)) ;;
    *) [ "$code" = "200" ] && mark="✓" || mark="?" ;;
  esac
  printf '%s %-20s %-4s %s\n' "$mark" "$fn" "$code" "$json"
}

probe conv_pin            '{"token":"x","conv_id":1,"on_":true}'
probe conv_read           '{"token":"x","conv_id":1}'
probe conv_mute           '{"token":"x","conv_id":1,"on_":true}'
probe conv_hide           '{"token":"x","conv_id":1}'
probe conv_rename         '{"token":"x","conv_id":1,"title":"t"}'
probe conv_setbg          '{"token":"x","conv_id":1,"bg":""}'
probe conv_announce       '{"token":"x","conv_id":1,"text_":"hi"}'
probe conv_setadmin       '{"token":"x","conv_id":1,"user_id":2,"on_":true}'
probe block_set           '{"token":"x","user_id":2,"on_":true}'
probe friend_remove       '{"token":"x","user_id":2}'
probe remark_set          '{"token":"x","target_id":2,"name":"n"}'
probe report_add          '{"token":"x","kind":"msg","target":"1","reason":"r"}'
probe post_create         '{"token":"x","text_":"p","image":""}'
probe post_like           '{"token":"x","post_id":1}'
probe post_comment        '{"token":"x","post_id":1,"text_":"c"}'
probe post_comments_list  '{"token":"x","post_id":1}'
probe user_find           '{"token":"x","q":"a","limit_":5}'
probe search_messages     '{"token":"x","q":"a","conv_id":1,"limit_":5}'
probe recalled_list       '{"token":"x","conv":1}'
probe diag_log            '{"token":"x","note":"n","payload":"p"}'

echo "---"
[ "$bad" = 0 ] && echo "20/20 解析正常" || echo "$bad 个函数 PGRST202"
exit "$bad"
