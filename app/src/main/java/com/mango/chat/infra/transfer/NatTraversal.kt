package com.mango.chat.infra.transfer

import java.io.ByteArrayInputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.HttpURLConnection
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.URL
import javax.xml.parsers.DocumentBuilderFactory

/**
 * 让路由**自愿**给本机开一个入站口子。
 *
 * 只走两条标准协议，不做任何凭据猜测：
 *   1. UPnP-IGD（IPv4）        —— AddPortMapping，路由器管理页能把这条映射列出来、也能撤销
 *   2. UPnP WANIPv6FirewallControl（IPv6）—— AddPinhole，等价的"放行入站"
 *
 * 都拿不到就返回 null，由上层回落（反向推 / 中继）。
 */
object NatTraversal {

    private const val SSDP_ADDR = "239.255.255.250"
    private const val SSDP_PORT = 1900
    private const val LEASE = 3600

    data class Device(val location: String, val xml: String)

    /** 探测结果，给日志与界面用。 */
    data class Result(
        val ipv4Mapped: Boolean,
        val v6Service: Boolean,
        val v6PinholeOk: Boolean,
        val externalIp: String?,
        val note: String,
    )

    private val ST_LIST = listOf(
        "urn:schemas-upnp-org:device:InternetGatewayDevice:2",
        "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
        "upnp:rootdevice",
    )

    fun tryOpen(port: Int): Result {
        val dev = discover() ?: return Result(false, false, false, null, "局域网内没有找到 IGD（路由器可能关了 UPnP）")
        val services = parseServices(dev.xml)
        val ipv4Ok = services.keys.firstOrNull {
            it.contains("WANIPConnection") || it.contains("WANPPPConnection")
        }?.let { svc ->
            val ctrl = services[svc] ?: return@let false
            addPortMapping(ctrl, svc, port)
        } ?: false
        val v6Key = services.keys.firstOrNull { it.contains("WANIPv6FirewallControl") }
        val pinholeOk = v6Key?.let { svc ->
            val ctrl = services[svc] ?: return@let false
            addPinhole(ctrl, svc, port)
        } ?: false
        val note = when {
            ipv4Ok && pinholeOk -> "v4 映射与 v6 放行都成功"
            ipv4Ok -> "只有 IPv4 映射成功"
            v6Key != null -> "路由器有 v6 防火墙服务，但 AddPinhole 被拒"
            else -> "路由器没有 WANIPv6FirewallControl 服务（国内机型常见）"
        }
        return Result(ipv4Ok, v6Key != null, pinholeOk, null, note)
    }

    // ---------------- SSDP ----------------
    private fun discover(): Device? = runCatching {
        DatagramSocket().use { sock ->
            sock.soTimeout = 1200
            sock.broadcast = true
            for (st in ST_LIST) {
                val msg = ("M-SEARCH * HTTP/1.1\r\n" +
                    "HOST: $SSDP_ADDR:$SSDP_PORT\r\n" +
                    "MAN: \"ssdp:discover\"\r\n" +
                    "MX: 2\r\nST: $st\r\n\r\n").toByteArray()
                sock.send(DatagramPacket(msg, msg.size, InetAddress.getByName(SSDP_ADDR), SSDP_PORT))
            }
            val buf = ByteArray(4096)
            val deadline = System.currentTimeMillis() + 2500
            while (System.currentTimeMillis() < deadline) {
                val p = DatagramPacket(buf, buf.size)
                sock.soTimeout = (deadline - System.currentTimeMillis()).toInt().coerceAtLeast(200)
                if (runCatching { sock.receive(p); true }.getOrDefault(false)) {
                    val text = String(p.data, 0, p.length)
                    val loc = text.lineSequence()
                        .firstOrNull { it.startsWith("LOCATION:", true) }
                        ?.substringAfter(':')?.trim() ?: continue
                    val xml = httpGet(loc) ?: continue
                    if (xml.contains("InternetGatewayDevice")) return@use Device(loc, xml)
                }
            }
        }
        null
    }.getOrNull()

    private fun httpGet(url: String): String? = runCatching {
        val c = (URL(url).openConnection() as HttpURLConnection).apply {
            connectTimeout = 2000; readTimeout = 3000; requestMethod = "GET"
        }
        try { c.inputStream.bufferedReader().readText() } finally { c.disconnect() }
    }.getOrNull()

    /** serviceType → controlURL（绝对地址）。 */
    private fun parseServices(xml: String): Map<String, String> = runCatching {
        val d = DocumentBuilderFactory.newInstance().newDocumentBuilder()
            .parse(ByteArrayInputStream(xml.toByteArray()))
        val out = LinkedHashMap<String, String>()
        val base = xml.substringAfter("<URLBase>", "").substringBefore("</URLBase>").trim()
        val nodes = d.getElementsByTagName("service")
        for (i in 0 until nodes.length) {
            val el = nodes.item(i)
            var type = ""; var ctrl = ""
            val kids = el.childNodes
            for (j in 0 until kids.length) {
                when (kids.item(j).nodeName) {
                    "serviceType" -> type = kids.item(j).textContent.trim()
                    "controlURL" -> ctrl = kids.item(j).textContent.trim()
                }
            }
            if (type.isNotEmpty() && ctrl.isNotEmpty()) {
                val abs = when {
                    ctrl.startsWith("http") -> ctrl
                    base.isNotEmpty() -> base.trimEnd('/') + "/" + ctrl.trimStart('/')
                    else -> ctrl
                }
                out[type] = abs
            }
        }
        out
    }.getOrDefault(emptyMap())

    // ---------------- IPv4 端口映射 ----------------
    private fun addPortMapping(ctrlUrl: String, serviceType: String, port: Int): Boolean {
        val body = """<?xml version="1.0"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">
<s:Body><u:AddPortMapping xmlns:u="$serviceType">
<NewRemoteHost></NewRemoteHost><NewExternalPort>$port</NewExternalPort>
<NewProtocol>TCP</NewProtocol><NewInternalPort>$port</NewInternalPort>
<NewInternalClient>${PeerServer.localIp() ?: return false}</NewInternalClient>
<NewEnabled>1</NewEnabled><NewPortMappingDescription>SChat-P2P</NewPortMappingDescription>
<NewLeaseDuration>$LEASE</NewLeaseDuration>
</u:AddPortMapping></s:Body></s:Envelope>"""
        return soap(ctrlUrl, serviceType, "AddPortMapping", body)
    }

    // ---------------- IPv6 pinhole ----------------
    private fun addPinhole(ctrlUrl: String, serviceType: String, port: Int): Boolean {
        val v6 = PeerServer.publicIpv6() ?: return false
        // AddPinhole(RemoteHost, RemotePort, InternalClient, InternalPort, Protocol, LeaseTime)
        // 家宽不可能固定公网对端，用空对端 + 通配协议（IPv6+TCP = 6）
        val body = """<?xml version="1.0"?>
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">
<s:Body><u:AddPinhole xmlns:u="$serviceType">
<RemoteHost></RemoteHost><RemotePort>0</RemotePort>
<InternalClient>$v6</InternalClient><InternalPort>$port</InternalPort>
<Protocol>6</Protocol><LeaseTime>$LEASE</LeaseTime>
</u:AddPinhole></s:Body></s:Envelope>"""
        return soap(ctrlUrl, serviceType, "AddPinhole", body)
    }

    private fun soap(url: String, serviceType: String, action: String, body: String): Boolean = runCatching {
        val c = (URL(url).openConnection() as HttpURLConnection).apply {
            requestMethod = "POST"
            doOutput = true
            connectTimeout = 2500
            readTimeout = 3500
            setRequestProperty("Content-Type", "text/xml; charset=\"utf-8\"")
            setRequestProperty("SOAPAction", "\"$serviceType#$action\"")
            setRequestProperty("Connection", "close")
        }
        try {
            c.outputStream.use { it.write(body.toByteArray()) }
            val code = c.responseCode
            if (code !in 200..299) {
                android.util.Log.d("SChatNat", "$action 失败 HTTP $code")
            }
            code in 200..299
        } finally { c.disconnect() }
    }.getOrDefault(false)
}
