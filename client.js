// http://www.websocket.org/echo.html
const button = document.querySelector("button");
const output = document.querySelector("#output");
const textarea = document.querySelector("textarea");
const responseView = document.querySelector("#responseView");
const wsUri = "ws://127.0.0.1/";
const websocket = new WebSocket(wsUri);

button.addEventListener("click", onClickButton);

websocket.onopen = (e) => {
  writeToScreen("CONNECTED");
  doSend("WebSocket rocks");
};

websocket.onclose = (e) => {
  writeToScreen("DISCONNECTED");
};

websocket.onmessage = (e) => {
  writeToScreen(`<span>RESPONSE: ${e.data}</span>`);
  renderLatestResponse(e.data);
};

websocket.onerror = (e) => {
  writeToScreen(`<span class="error">ERROR:</span> ${e.data}`);
};

function doSend(message) {
  writeToScreen(`SENT: ${message}`);
  websocket.send(message);
}

function writeToScreen(message) {
  output.insertAdjacentHTML("afterbegin", `<p>${message}</p>`);
}

function renderLatestResponse(data) {

    console.log("qwqweq");
    
  if (!responseView) return;

  console.log("res", data);
  
  const text = String(data ?? "");
  const looksLikeFullHtmlDoc =
    /^\s*<!doctype/i.test(text) || /^\s*<html[\s>]/i.test(text);

  // Full HTML documents (<!doctype>/<html>) won't reliably render inside a <div>.
  // Use an iframe so the browser can treat it as its own document.
  if (looksLikeFullHtmlDoc) {
    responseView.innerHTML = "";
    const iframe = document.createElement("iframe");
    iframe.style.width = "100%";
    iframe.style.height = "320px";
    iframe.style.border = "1px solid #eee";
    // Many pages (e.g. Vite) include scripts like "/@vite/client". If we run them inside
    // srcdoc we can hit CORS/origin issues. For a clean "preview", strip scripts.
    const previewHtml = text.replace(/<script\b[^>]*>[\s\S]*?<\/script\s*>/gi, "");
    iframe.srcdoc = previewHtml;
    responseView.appendChild(iframe);
    return;
  }

  // HTML fragments: render directly.
  responseView.innerHTML = text;
}

function onClickButton() {
  const text = textarea.value;

  text && doSend(text);
  textarea.value = "";
  textarea.focus();
}