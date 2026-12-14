// Bridge transport for WebGL builds.
// Location is fixed by M11 §1: Assets/Plugins/WebGL/*.jslib is the only jslib location; do not move it
// back under Assets/Scripts (a second copy would bind twice and the build would fail to link).
// C# -> JS : RoboBridgeSend / RoboBridgeHasHost via [DllImport("__Internal")] (WebGLBridgeTransport.cs).
// JS -> C# : unityInstance.SendMessage('Bridge', 'OnBridgeMessage', json) from the page host
//            window.__roboBridge (names locked by docs/03-模块设计/M11-桥接与契约.md §1).
// Missing page host: warn once, drop the message, never throw into the engine main loop (M11 §5).

var __roboBridgeHostWarned = false;

mergeInto(LibraryManager.library, {

  RoboBridgeHasHost: function () {
    if (typeof window === 'undefined') {
      return 0;
    }
    var host = window.__roboBridge;
    return (host && typeof host.receive === 'function') ? 1 : 0;
  },

  RoboBridgeSend: function (jsonPtr) {
    var json = UTF8ToString(jsonPtr);
    if (typeof window === 'undefined') {
      return;
    }

    var host = window.__roboBridge;
    if (!host || typeof host.receive !== 'function') {
      if (!__roboBridgeHostWarned) {
        __roboBridgeHostWarned = true;
        console.warn('[RoboBridge] window.__roboBridge is missing or has no receive(json); downstream messages are dropped.');
      }
      return;
    }

    try {
      host.receive(json);
    } catch (error) {
      console.error('[RoboBridge] downstream handler threw: ' + (error && error.message ? error.message : error));
    }
  }

});
