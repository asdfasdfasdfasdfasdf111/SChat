package com.mango.chat.store

object Replies {
    private val generic = listOf(
        "哈哈，好",
        "等我一下",
        "可以",
        "真的吗？",
        "我去",
        "太好了",
        "刚看到——太棒了",
        "就这么办",
        "马上到",
        "先喝咖啡，必须的",
        "你太厉害了",
        "快跟我说说",
    )

    private val questions = listOf(
        "好问题——我想想",
        "说实话，不知道",
        "对，肯定",
        "嗯，明天？",
    )

    fun pick(text: String, index: Int): String {
        val t = text.lowercase()
        return when {
            t.contains("photo") || t.contains("pic") || t.contains("照片") || t.contains("图") -> "这构图不错，光也在帮忙"
            t.contains("voice") || t.contains("语音") -> "收到，正听"
            t.contains("coffee") || t.contains("咖啡") -> "当然。老地方？"
            t.contains("hello") || t.contains("hey") || t.contains("hi ") ||
                t.contains("你好") || t.contains("嘿") || t.contains("在吗") -> "嘿！今天怎么样？"
            t.contains("mango") || t.contains("芒果") -> "芒果蛋糕是家传秘方"
            t.contains("friday") || t.contains("tomorrow") || t.contains("tonight") ||
                t.contains("周五") || t.contains("明天") || t.contains("今晚") -> "我会到"
            t.contains("love") || t.contains("喜欢") -> "你最好"
            t.contains("bye") || t.contains("再见") -> "回头聊！"
            t.trim().endsWith("?") || t.trim().endsWith("？") -> questions[index.mod(questions.size)]
            else -> generic[index.mod(generic.size)]
        }
    }

    private val ambient = listOf(
        "还醒着吗？",
        "刚看到照片——太美了",
        "晚点喝咖啡？",
        "看新闻了吗？",
        "新店开了",
        "有空把链接发我",
        "我在楼下了",
        "晚五分钟",
        "那是个好主意",
        "看窗外——天",
    )

    fun ambient(index: Int) = ambient[index.mod(ambient.size)]
}
