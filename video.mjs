const byId = (id) => document.getElementById(id);
const status = byId("status");
let call;

function reset(message) {
  const previous = call;
  call = undefined;
  previous?.abort.abort();
  previous?.stream?.getTracks().forEach((track) => track.stop());
  previous?.peer.close();
  byId("local").srcObject = null;
  byId("remote").srcObject = null;
  byId("outgoing").value = "";
  for (const id of ["offer", "answer"]) byId(id).disabled = false;
  for (const id of ["finish", "copy", "mic", "stop"]) byId(id).disabled = true;
  byId("mic").textContent = "Microfoon uit";
  byId("mic").setAttribute("aria-pressed", "false");
  status.textContent = message;
}

function readCode(expectedType) {
  const { type, sdp } = JSON.parse(byId("incoming").value);
  if (type !== expectedType || typeof sdp !== "string" || !sdp.startsWith("v=0")) {
    throw new Error("De ontvangen code past niet bij deze stap.");
  }
  return { type, sdp };
}

async function waitForCandidates(peer, signal) {
  if (peer.iceGatheringState === "complete") return;
  await new Promise((resolve, reject) => {
    const timeout = setTimeout(() => complete(new Error("Netwerkgegevens ophalen duurde te lang.")), 12000);
    const check = () => { if (peer.iceGatheringState === "complete") complete(); };
    const cancel = () => complete(signal.reason);
    function complete(error) {
      clearTimeout(timeout);
      peer.removeEventListener("icegatheringstatechange", check);
      signal.removeEventListener("abort", cancel);
      if (error) reject(error);
      else resolve();
    }
    peer.addEventListener("icegatheringstatechange", check);
    signal.addEventListener("abort", cancel, { once: true });
    if (signal.aborted) cancel();
    else check();
  });
}

async function start(asCaller) {
  if (call) return;
  let current;
  try {
    const invitation = asCaller ? undefined : readCode("offer");
    const peer = new RTCPeerConnection({ iceServers: [] });
    current = { peer, abort: new AbortController() };
    call = current;
    byId("offer").disabled = byId("answer").disabled = true;
    byId("stop").disabled = false;
    status.textContent = "Wachten op toegang tot camera en microfoon.";
    peer.ontrack = ({ streams }) => {
      if (call === current && streams[0]) byId("remote").srcObject = streams[0];
    };
    peer.onconnectionstatechange = () => {
      if (call !== current) return;
      if (peer.connectionState === "connected") status.textContent = "Gesprek actief.";
      if (peer.connectionState === "disconnected") status.textContent = "Verbinding tijdelijk onderbroken.";
      if (peer.connectionState === "failed" || peer.connectionState === "closed") {
        reset("Het gesprek is beëindigd door een verbindingsprobleem.");
      }
    };
    const media = await navigator.mediaDevices.getUserMedia({ video: true, audio: true });
    if (call !== current) {
      media.getTracks().forEach((track) => track.stop());
      return;
    }
    current.stream = media;
    byId("local").srcObject = media;
    for (const track of media.getTracks()) peer.addTrack(track, media);
    byId("mic").disabled = false;
    if (invitation) await peer.setRemoteDescription(invitation);
    const description = asCaller ? await peer.createOffer() : await peer.createAnswer();
    await peer.setLocalDescription(description);
    await waitForCandidates(peer, current.abort.signal);
    if (current !== call) return;
    byId("outgoing").value = JSON.stringify(peer.localDescription);
    byId("copy").disabled = false;
    byId("finish").disabled = !asCaller;
    status.textContent = asCaller ? "Stuur de uitnodiging en plak daarna de antwoordcode." : "Stuur de antwoordcode terug.";
  } catch (error) {
    if (!current || current === call) reset(error.message || "Videogesprek kon niet starten.");
  }
}

byId("offer").onclick = () => start(true);
byId("answer").onclick = () => start(false);
byId("finish").onclick = async () => {
  const current = call;
  if (!current || current.peer.signalingState !== "have-local-offer") return;
  byId("finish").disabled = true;
  try {
    await current.peer.setRemoteDescription(readCode("answer"));
    if (current === call && current.peer.connectionState !== "connected") status.textContent = "Verbinding wordt opgezet.";
  } catch (error) {
    if (current !== call) return;
    status.textContent = error.message;
    byId("finish").disabled = false;
  }
};
byId("copy").onclick = async () => {
  try { await navigator.clipboard.writeText(byId("outgoing").value); }
  catch { byId("outgoing").select(); status.textContent = "Selecteer en kopieer de code handmatig."; }
};
byId("mic").onclick = () => {
  const tracks = call?.stream?.getAudioTracks();
  if (!tracks?.length) return;
  const mute = tracks.some((track) => track.enabled);
  tracks.forEach((track) => { track.enabled = !mute; });
  byId("mic").textContent = mute ? "Microfoon aan" : "Microfoon uit";
  byId("mic").setAttribute("aria-pressed", String(mute));
};
byId("stop").onclick = () => reset("Gesprek gestopt.");
window.addEventListener("pagehide", () => reset("Gesprek gestopt."));
