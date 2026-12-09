use std::collections::HashMap;
use std::io;
use std::net::{IpAddr, Ipv4Addr, Ipv6Addr, SocketAddr, TcpListener as StdListener};
use std::path::PathBuf;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex, RwLock};
use std::time::Duration;

use axum::Router;
use axum::body::{Body as AxumBody, BodyDataStream};
use axum::extract::connect_info::Connected;
use axum::extract::{ConnectInfo, Request, State};
use axum::http::{HeaderMap, HeaderName, HeaderValue, Method, StatusCode, Version, header};
use axum::response::Response;
use axum::serve::IncomingStream;
use bytes::Bytes;
use futures_util::{StreamExt, stream};
use tokio::net::{TcpListener, TcpStream};
use tokio::runtime::Runtime;
use tokio::sync::{Semaphore, mpsc, oneshot, watch};

use crate::files;
use crate::host;
use crate::websocket::{self, Socket};

/// What the embedding host sees of a request before it answers. Borrowed for the duration of [`Handler::request`].
pub struct RequestHead<'a> {
    /// The request's id. A WebSocket accepted for it keeps the id as its connection id.
    pub id: u64,
    pub method: &'a Method,
    /// The request target as sent: the path and query, still percent-encoded.
    pub target: &'a str,
    pub headers: &'a HeaderMap,
    pub remote: SocketAddr,
    pub local: SocketAddr,
    /// Whether the request is a WebSocket upgrade the server can accept with [`Server::accept_websocket`].
    pub websocket: bool,
}

/// The kind of a WebSocket data message.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(u32)]
pub enum MessageKind {
    Text = 1,
    Binary = 2,
}

/// A close frame the peer sent.
pub struct WebSocketClose<'a> {
    pub code: u16,
    pub reason: &'a str,
}

/// One read of a request body ([`Server::read`]).
pub enum BodyRead<'a> {
    /// The next chunk; the slice is valid during the call only.
    Data(&'a [u8]),
    /// The body ended.
    End,
    /// The body failed or the request ended.
    Failed,
}

/// The embedding host. Every method is called on a server thread and must return without waiting on the server: a
/// host that does work queues it.
pub trait Handler: Send + Sync + 'static {
    /// A request arrived. Answer it by id with [`Server::respond`] or [`Server::accept_websocket`], from any thread.
    fn request(&self, head: &RequestHead<'_>);
    /// The requester disconnected before the response completed, or the server stopped. A later answer is ignored.
    fn request_aborted(&self, id: u64);
    /// A WebSocket message. `data` stays valid until the host calls [`Server::consume`] for `message`, or
    /// [`Server::release_websocket`]; until then the message counts against the connection's receive window.
    fn message(&self, connection: u64, message: u64, kind: MessageKind, data: &[u8]);
    /// The connection ended: the peer's close frame, or `None` when the transport ended without one. Called once.
    fn closed(&self, connection: u64, close: Option<WebSocketClose<'_>>);
    /// A write the server answered with [`WriteOutcome::Pending`] was accepted (`true`) or failed (`false`).
    fn completed(&self, token: u64, accepted: bool);
    /// The result of [`Server::read`] with `token`.
    fn received(&self, token: u64, read: BodyRead<'_>);
    /// With [`ServerConfig::check_peers`]: whether to serve a connection the listener accepted, from its peer's address
    /// and the listener's, before the server reads anything from it. Called on a blocking thread, so it may look the
    /// peer up; a refused connection is closed without a response.
    fn admit(&self, remote: SocketAddr, local: SocketAddr) -> bool {
        let _ = (remote, local);
        true
    }
}

/// The listener and its limits.
#[derive(Clone, Debug)]
pub struct ServerConfig {
    /// Listen on every interface instead of loopback. The `Host` check applies only to loopback listeners.
    pub all_interfaces: bool,
    /// Listen on the IPv6 loopback address `[::1]` instead of `127.0.0.1`. A host that serves a page framed by a page
    /// of an IPv4 loopback origin listens here too, so the frame is cross-site and receives none of that page's cookies.
    /// Ignored with `all_interfaces`.
    pub ipv6_loopback: bool,
    /// The port, or 0 for one the system chooses.
    pub port: u16,
    /// Worker threads of the server's runtime.
    pub worker_threads: usize,
    /// The largest WebSocket message the server reassembles; a larger one closes the connection with 1009.
    pub max_message_bytes: usize,
    /// Messages a connection may deliver before the host consumed earlier ones.
    pub receive_window: usize,
    /// Ask [`Handler::admit`] about every accepted connection before serving it.
    pub check_peers: bool,
}

impl Default for ServerConfig {
    fn default() -> Self {
        Self {
            all_interfaces: false,
            ipv6_loopback: false,
            port: 0,
            worker_threads: 1,
            max_message_bytes: 64 << 20,
            receive_window: 64,
            check_peers: false,
        }
    }
}

/// How the body of a response is supplied.
pub enum Body {
    /// No body; the headers say what a HEAD request would have received.
    Empty,
    /// This whole body, held in memory. The server sends it as is, so the headers should not name another length.
    Bytes(Bytes),
    /// Chunks follow through [`Server::write`] and end with [`Server::end`].
    Stream,
    /// The file at this path, which the host resolved and admitted. The server answers a single byte range.
    File(PathBuf),
}

/// The result of a write.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum WriteOutcome {
    /// The data is queued within the granted capacity.
    Accepted,
    /// The queue is full: [`Handler::completed`] reports the token once the data is queued or failed.
    Pending,
    /// Only from [`Server::queue`]: the data is queued and the caller holds the connection's write. It calls
    /// [`Server::flush`] soon, from any thread; sends until then are queued behind it and written together.
    Flush,
}

#[derive(Debug)]
pub enum ServerError {
    InvalidArgument(&'static str),
    /// No request or connection with this id waits for this call.
    UnknownId,
    /// The requester or connection is gone.
    Closed,
    Bind(io::Error),
    Runtime(io::Error),
}

impl std::fmt::Display for ServerError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            Self::InvalidArgument(what) => write!(f, "invalid argument: {what}"),
            Self::UnknownId => f.write_str("no request or connection with this id is waiting"),
            Self::Closed => f.write_str("the requester or connection is closed"),
            Self::Bind(error) => write!(f, "the listener could not be bound: {error}"),
            Self::Runtime(error) => write!(f, "the server runtime could not start: {error}"),
        }
    }
}

impl std::error::Error for ServerError {}

pub(crate) enum Payload {
    Empty,
    Bytes(Bytes),
    Stream(mpsc::Receiver<Result<Bytes, io::Error>>),
    File(PathBuf),
}

pub(crate) enum Decision {
    Respond { status: StatusCode, headers: HeaderMap, payload: Payload },
    Accept { protocol: Option<String>, headers: HeaderMap, socket: Arc<Socket> },
}

type BodySender = mpsc::Sender<Result<Bytes, io::Error>>;
/// A request's body while it has not completed, and the signal of its completion (`Server::read`).
type RequestBody = (Option<BodyDataStream>, watch::Receiver<()>);

pub(crate) struct Inner {
    handler: Arc<dyn Handler>,
    pub(crate) config: ServerConfig,
    port: u16,
    next_id: AtomicU64,
    pending: Mutex<HashMap<u64, oneshot::Sender<Decision>>>,
    bodies: Mutex<HashMap<u64, BodySender>>,
    // The request bodies of requests that have not completed: None while a read holds one. The receiver ends when the
    // request completes (its RequestGuard drops), which ends a read that still waits for the peer.
    requests: Mutex<HashMap<u64, RequestBody>>,
    pub(crate) sockets: Mutex<HashMap<u64, Arc<Socket>>>,
    // true once the server stopped: no handler call starts after stop took the write lock.
    stopped: RwLock<bool>,
    runtime: tokio::runtime::Handle,
}

impl Inner {
    // Calls the handler unless the server stopped. A stop waits for calls in progress.
    pub(crate) fn notify(&self, call: impl FnOnce(&dyn Handler)) {
        let stopped = self.stopped.read().unwrap_or_else(|poisoned| poisoned.into_inner());
        if !*stopped {
            call(self.handler.as_ref());
        }
    }

    // Handler::admit unless the server stopped, which refuses. A stop waits for checks in progress.
    fn admit(&self, remote: SocketAddr, local: SocketAddr) -> bool {
        let stopped = self.stopped.read().unwrap_or_else(|poisoned| poisoned.into_inner());
        !*stopped && self.handler.admit(remote, local)
    }

    pub(crate) fn spawn<F>(&self, future: F)
    where
        F: std::future::Future<Output = ()> + Send + 'static,
    {
        self.runtime.spawn(future);
    }

    fn is_stopped(&self) -> bool {
        *self.stopped.read().unwrap_or_else(|poisoned| poisoned.into_inner())
    }
}

// Connections checked at once: more wait for a check to end before the listener accepts again, so a flood of connections
// cannot take every blocking thread.
const PEER_CHECKS: usize = 8;

/// The listener under axum. With [`ServerConfig::check_peers`] each accepted connection is served only once
/// [`Handler::admit`] allowed it, on a blocking thread, before anything is read from it; a refused one is closed. Checks
/// run concurrently, so a slow one does not hold the others, and admitted connections are served in the order their
/// checks ended.
pub(crate) struct AdmittingListener {
    listener: TcpListener,
    inner: Arc<Inner>,
    checks: Arc<Semaphore>,
    sender: mpsc::Sender<(TcpStream, SocketAddr)>,
    admitted: mpsc::Receiver<(TcpStream, SocketAddr)>,
}

impl AdmittingListener {
    fn new(listener: TcpListener, inner: Arc<Inner>) -> Self {
        let (sender, admitted) = mpsc::channel(PEER_CHECKS);
        Self { listener, inner, checks: Arc::new(Semaphore::new(PEER_CHECKS)), sender, admitted }
    }

    fn check(&self, stream: TcpStream, remote: SocketAddr, permit: tokio::sync::OwnedSemaphorePermit) {
        let inner = self.inner.clone();
        let sender = self.sender.clone();
        self.inner.spawn(async move {
            let _permit = permit;
            let Ok(local) = stream.local_addr() else {
                return;
            };
            let admitted = tokio::task::spawn_blocking(move || inner.admit(remote, local)).await.unwrap_or(false);
            if admitted {
                let _ = sender.send((stream, remote)).await;
            }
            // A refused stream is dropped here: closed without a response.
        });
    }
}

impl axum::serve::Listener for AdmittingListener {
    type Io = TcpStream;
    type Addr = SocketAddr;

    async fn accept(&mut self) -> (TcpStream, SocketAddr) {
        loop {
            if !self.inner.config.check_peers {
                match self.listener.accept().await {
                    Ok(accepted) => return accepted,
                    Err(error) => accept_failed(error).await,
                }
                continue;
            }
            tokio::select! {
                Some(admitted) = self.admitted.recv() => return admitted,
                permit = self.checks.clone().acquire_owned() => {
                    let Ok(permit) = permit else { continue };
                    tokio::select! {
                        Some(admitted) = self.admitted.recv() => {
                            drop(permit);
                            return admitted;
                        }
                        accepted = self.listener.accept() => match accepted {
                            Ok((stream, remote)) => self.check(stream, remote, permit),
                            Err(error) => accept_failed(error).await,
                        },
                    }
                }
            }
        }
    }

    fn local_addr(&self) -> io::Result<SocketAddr> {
        self.listener.local_addr()
    }
}

// As axum's listener: a failed connection is skipped, any other error (such as too many open files) waits a moment.
async fn accept_failed(error: io::Error) {
    if !matches!(
        error.kind(),
        io::ErrorKind::ConnectionRefused | io::ErrorKind::ConnectionAborted | io::ErrorKind::ConnectionReset
    ) {
        tokio::time::sleep(Duration::from_secs(1)).await;
    }
}

/// A running server. Dropping it stops it.
pub struct Server {
    inner: Arc<Inner>,
    runtime: Option<Runtime>,
    shutdown: watch::Sender<bool>,
}

#[derive(Clone, Copy, Debug)]
pub(crate) struct Peer {
    remote: SocketAddr,
    local: SocketAddr,
}

impl Connected<IncomingStream<'_, AdmittingListener>> for Peer {
    fn connect_info(stream: IncomingStream<'_, AdmittingListener>) -> Self {
        // Called once per accepted connection, before it is served. Without TCP_NODELAY a response written as head and
        // body waits for the client's delayed acknowledgement (about 40 ms on Linux); Kestrel sets it too.
        let _ = stream.io().set_nodelay(true);
        let remote = *stream.remote_addr();
        let local = stream.io().local_addr().unwrap_or_else(|_| SocketAddr::new(IpAddr::V4(Ipv4Addr::LOCALHOST), 0));
        Self { remote, local }
    }
}

impl Server {
    /// Binds the listener and starts serving. Returns once the port is bound.
    pub fn start(config: ServerConfig, handler: Arc<dyn Handler>) -> Result<Self, ServerError> {
        if config.worker_threads == 0 || config.worker_threads > 64 {
            return Err(ServerError::InvalidArgument("worker_threads must be between 1 and 64"));
        }
        if config.max_message_bytes == 0 || config.receive_window == 0 {
            return Err(ServerError::InvalidArgument("max_message_bytes and receive_window must be positive"));
        }
        let address = if config.all_interfaces {
            IpAddr::V4(Ipv4Addr::UNSPECIFIED)
        } else if config.ipv6_loopback {
            IpAddr::V6(Ipv6Addr::LOCALHOST)
        } else {
            IpAddr::V4(Ipv4Addr::LOCALHOST)
        };
        let listener = StdListener::bind(SocketAddr::new(address, config.port)).map_err(ServerError::Bind)?;
        listener.set_nonblocking(true).map_err(ServerError::Bind)?;
        let port = listener.local_addr().map_err(ServerError::Bind)?.port();
        let runtime = tokio::runtime::Builder::new_multi_thread()
            .worker_threads(config.worker_threads)
            .max_blocking_threads(4)
            .thread_name("runic-artifex-server")
            .enable_io()
            .enable_time()
            .build()
            .map_err(ServerError::Runtime)?;
        let inner = Arc::new(Inner {
            handler,
            config,
            port,
            next_id: AtomicU64::new(1),
            pending: Mutex::new(HashMap::new()),
            bodies: Mutex::new(HashMap::new()),
            requests: Mutex::new(HashMap::new()),
            sockets: Mutex::new(HashMap::new()),
            stopped: RwLock::new(false),
            runtime: runtime.handle().clone(),
        });
        let (shutdown, mut stopping) = watch::channel(false);
        let listener = {
            let _entered = runtime.enter();
            TcpListener::from_std(listener).map_err(ServerError::Bind)?
        };
        let listener = AdmittingListener::new(listener, inner.clone());
        let app = Router::new().fallback(handle).with_state(inner.clone());
        runtime.spawn(async move {
            let service = app.into_make_service_with_connect_info::<Peer>();
            let _ = axum::serve(listener, service)
                .with_graceful_shutdown(async move {
                    let _ = stopping.wait_for(|stopped| *stopped).await;
                })
                .await;
        });
        Ok(Self { inner, runtime: Some(runtime), shutdown })
    }

    /// The bound port.
    pub fn port(&self) -> u16 {
        self.inner.port
    }

    /// Answers request `id` with a response. Headers are sent as given, after the server's defaults for the ones
    /// missing (`X-Content-Type-Options: nosniff`, and `X-Frame-Options: SAMEORIGIN` unless a
    /// `Content-Security-Policy` names `frame-ancestors`, which then decides alone).
    pub fn respond(&self, id: u64, status: StatusCode, headers: HeaderMap, body: Body) -> Result<(), ServerError> {
        self.inner.respond(id, status, headers, body)
    }

    /// Writes the next chunk of request `id`'s streamed body.
    pub fn write(&self, id: u64, data: Bytes, token: u64) -> Result<WriteOutcome, ServerError> {
        let sender = self.inner.bodies.lock().unwrap().get(&id).cloned().ok_or(ServerError::UnknownId)?;
        offer(&self.inner, sender, Ok(data), token)
    }

    /// Reads the next chunk of request `id`'s body. [`Handler::received`] reports it with `token`, from a server
    /// thread; one read of a request is in progress at a time. Reading after the response is allowed until the request
    /// completes; a read still waiting for the peer then ends with [`BodyRead::Failed`], so a peer that stalls its body
    /// cannot keep the connection after its response.
    pub fn read(&self, id: u64, token: u64) -> Result<(), ServerError> {
        let (mut body, mut ended) = {
            let mut requests = self.inner.requests.lock().unwrap();
            let (slot, ended) = requests.get_mut(&id).ok_or(ServerError::UnknownId)?;
            let body = slot.take().ok_or(ServerError::InvalidArgument("a read of this request is in progress"))?;
            (body, ended.clone())
        };
        let inner = self.inner.clone();
        self.inner.spawn(async move {
            let next = tokio::select! {
                next = body.next() => next,
                // The sender drops when the request completes.
                _ = ended.changed() => {
                    inner.notify(|handler| handler.received(token, BodyRead::Failed));
                    return;
                }
            };
            // The body returns to the request, unless it completed meanwhile, before the host hears of the chunk: a host
            // that starts the next read from the callback must find it there.
            if let Some((slot, _)) = inner.requests.lock().unwrap().get_mut(&id) {
                *slot = Some(body);
            }
            match &next {
                Some(Ok(chunk)) => inner.notify(|handler| handler.received(token, BodyRead::Data(chunk))),
                Some(Err(_)) => inner.notify(|handler| handler.received(token, BodyRead::Failed)),
                None => inner.notify(|handler| handler.received(token, BodyRead::End)),
            }
        });
        Ok(())
    }

    /// Ends request `id`'s streamed body.
    pub fn end(&self, id: u64) -> Result<(), ServerError> {
        self.inner.bodies.lock().unwrap().remove(&id).map(drop).ok_or(ServerError::UnknownId)
    }

    /// Aborts request `id`: before the response, the requester's connection closes; after it, the body ends with an
    /// error, which closes the connection.
    pub fn abort(&self, id: u64) {
        if self.inner.pending.lock().unwrap().remove(&id).is_some() {
            return;
        }
        if let Some(sender) = self.inner.bodies.lock().unwrap().remove(&id) {
            let _ = sender.try_send(Err(io::Error::other("the host aborted the response")));
        }
    }

    /// Accepts WebSocket request `id` with the chosen subprotocol. The connection id is `id`; messages may be sent at
    /// once and are delivered after the handshake.
    pub fn accept_websocket(&self, id: u64, protocol: Option<String>, headers: HeaderMap) -> Result<(), ServerError> {
        let decision = self.inner.pending.lock().unwrap().remove(&id).ok_or(ServerError::UnknownId)?;
        let socket = Socket::new(id, self.inner.config.receive_window);
        self.inner.sockets.lock().unwrap().insert(id, socket.clone());
        // The decision carries the socket, so a release before the handshake still completes it and then closes.
        if decision.send(Decision::Accept { protocol, headers, socket }).is_err() {
            self.inner.sockets.lock().unwrap().remove(&id);
            return Err(ServerError::Closed);
        }
        Ok(())
    }

    /// Sends a message on connection `connection`. When no other write is in progress the message is written from
    /// `data` on the calling thread; otherwise it is copied into the connection's queue.
    pub fn send(
        &self,
        connection: u64,
        kind: MessageKind,
        data: impl AsRef<[u8]>,
        token: u64,
    ) -> Result<WriteOutcome, ServerError> {
        websocket::send(&self.inner, connection, websocket::Outgoing::Data(kind, data.as_ref()), token, false)
    }

    /// Queues a message on connection `connection` without writing it. [`WriteOutcome::Flush`] gives the caller the
    /// connection's write: it calls [`Server::flush`], and every message queued until then goes out in one write.
    pub fn queue(
        &self,
        connection: u64,
        kind: MessageKind,
        data: impl AsRef<[u8]>,
        token: u64,
    ) -> Result<WriteOutcome, ServerError> {
        websocket::send(&self.inner, connection, websocket::Outgoing::Data(kind, data.as_ref()), token, true)
    }

    /// Writes connection `connection`'s queue after [`Server::queue`] answered [`WriteOutcome::Flush`]. What the socket
    /// cannot take at once is written by the server's runtime.
    pub fn flush(&self, connection: u64) {
        websocket::flush(&self.inner, connection);
    }

    /// Sends a close frame after the queued messages. Later sends fail.
    pub fn close_websocket(
        &self,
        connection: u64,
        code: u16,
        reason: String,
        token: u64,
    ) -> Result<WriteOutcome, ServerError> {
        if reason.len() > 123 {
            return Err(ServerError::InvalidArgument("a close reason has at most 123 bytes"));
        }
        websocket::send(&self.inner, connection, websocket::Outgoing::Close(code, &reason), token, false)
    }

    /// Releases a delivered message, which frees its place in the receive window.
    pub fn consume(&self, connection: u64, message: u64) {
        if let Some(socket) = self.inner.sockets.lock().unwrap().get(&connection).cloned() {
            socket.consume(message);
        }
    }

    /// Ends connection `connection` without a close handshake.
    pub fn abort_websocket(&self, connection: u64) {
        if let Some(socket) = self.inner.sockets.lock().unwrap().get(&connection).cloned() {
            socket.abort();
        }
    }

    /// The host is done with connection `connection`: its undelivered messages are freed, and it is aborted unless the
    /// host queued a close, which is still written (the close handshake then ends within a grace period). No pointer
    /// from [`Handler::message`] for it may be used afterwards.
    pub fn release_websocket(&self, connection: u64) {
        if let Some(socket) = self.inner.sockets.lock().unwrap().remove(&connection) {
            if !socket.is_close_queued() {
                socket.abort();
            }
            socket.release();
        }
    }

    /// Stops the server: no handler call starts after this returns, pending requests fail and connections close.
    pub fn stop(mut self) {
        self.stop_core();
    }

    fn stop_core(&mut self) {
        let Some(runtime) = self.runtime.take() else {
            return;
        };
        *self.inner.stopped.write().unwrap_or_else(|poisoned| poisoned.into_inner()) = true;
        let _ = self.shutdown.send(true);
        self.inner.pending.lock().unwrap().clear();
        self.inner.bodies.lock().unwrap().clear();
        self.inner.requests.lock().unwrap().clear();
        for (_, socket) in self.inner.sockets.lock().unwrap().drain() {
            socket.abort();
            socket.release();
        }
        // A runtime cannot be shut down from one of its own threads.
        if tokio::runtime::Handle::try_current().is_ok() {
            std::thread::spawn(move || runtime.shutdown_timeout(Duration::from_secs(2)));
        } else {
            runtime.shutdown_timeout(Duration::from_secs(2));
        }
    }
}

impl Drop for Server {
    fn drop(&mut self) {
        self.stop_core();
    }
}

impl Inner {
    fn respond(&self, id: u64, status: StatusCode, headers: HeaderMap, body: Body) -> Result<(), ServerError> {
        let decision = self.pending.lock().unwrap().remove(&id).ok_or(ServerError::UnknownId)?;
        let payload = match body {
            Body::Empty => Payload::Empty,
            Body::Bytes(bytes) => Payload::Bytes(bytes),
            Body::File(path) => Payload::File(path),
            Body::Stream => {
                // Registered before the decision is sent, so the first write never misses the body.
                let (sender, receiver) = mpsc::channel(8);
                self.bodies.lock().unwrap().insert(id, sender);
                Payload::Stream(receiver)
            }
        };
        decision.send(Decision::Respond { status, headers, payload }).map_err(|_| {
            self.bodies.lock().unwrap().remove(&id);
            ServerError::Closed
        })
    }
}

pub(crate) fn offer<T: Send + 'static>(
    inner: &Arc<Inner>,
    sender: mpsc::Sender<T>,
    item: T,
    token: u64,
) -> Result<WriteOutcome, ServerError> {
    match sender.try_send(item) {
        Ok(()) => Ok(WriteOutcome::Accepted),
        Err(mpsc::error::TrySendError::Closed(_)) => Err(ServerError::Closed),
        Err(mpsc::error::TrySendError::Full(item)) => {
            let notify = inner.clone();
            inner.spawn(async move {
                let accepted = sender.send(item).await.is_ok();
                notify.notify(|handler| handler.completed(token, accepted));
            });
            Ok(WriteOutcome::Pending)
        }
    }
}

// Reports an abort for a request whose response did not complete, exactly once.
struct RequestGuard {
    inner: Arc<Inner>,
    id: u64,
    armed: bool,
    /// Dropped with the guard: a read in progress ends (Server::read).
    _ended: watch::Sender<()>,
}

impl RequestGuard {
    fn disarm(&mut self) {
        self.armed = false;
    }
}

impl Drop for RequestGuard {
    fn drop(&mut self) {
        self.inner.pending.lock().unwrap().remove(&self.id);
        self.inner.bodies.lock().unwrap().remove(&self.id);
        self.inner.requests.lock().unwrap().remove(&self.id);
        if self.armed {
            let id = self.id;
            self.inner.notify(|handler| handler.request_aborted(id));
        }
    }
}

fn defaults(headers: &mut HeaderMap) {
    headers.entry(header::X_CONTENT_TYPE_OPTIONS).or_insert(HeaderValue::from_static("nosniff"));
    // A response that names its framers with frame-ancestors, such as a page a host frames from another origin, gets no
    // X-Frame-Options: browsers that apply frame-ancestors ignore it (CSP 3), and SAMEORIGIN would refuse that framer
    // in those that do not.
    if !names_frame_ancestors(headers) {
        headers.entry(header::X_FRAME_OPTIONS).or_insert(HeaderValue::from_static("SAMEORIGIN"));
    }
}

fn names_frame_ancestors(headers: &HeaderMap) -> bool {
    headers.get_all(header::CONTENT_SECURITY_POLICY).iter().any(|value| {
        value.to_str().is_ok_and(|policy| {
            policy.split(';').any(|directive| {
                directive
                    .split_ascii_whitespace()
                    .next()
                    .is_some_and(|name| name.eq_ignore_ascii_case("frame-ancestors"))
            })
        })
    })
}

fn status_only(status: StatusCode) -> Response {
    let mut response = Response::new(AxumBody::empty());
    *response.status_mut() = status;
    defaults(response.headers_mut());
    response.headers_mut().insert(header::CACHE_CONTROL, HeaderValue::from_static("no-store"));
    response.headers_mut().insert(header::CONTENT_LENGTH, HeaderValue::from(0u64));
    response
}

fn is_upgrade(headers: &HeaderMap) -> bool {
    let has = |name: HeaderName, token: &str| {
        headers.get_all(name).iter().any(|value| {
            value.to_str().is_ok_and(|value| value.split(',').any(|part| part.trim().eq_ignore_ascii_case(token)))
        })
    };
    has(header::CONNECTION, "upgrade") && has(header::UPGRADE, "websocket")
}

async fn handle(State(inner): State<Arc<Inner>>, ConnectInfo(peer): ConnectInfo<Peer>, request: Request) -> Response {
    if inner.is_stopped() {
        return status_only(StatusCode::SERVICE_UNAVAILABLE);
    }
    let (mut parts, body) = request.into_parts();
    // RFC 9112 §3.2: more than one Host field line is a bad request, on any listener, before the Host check reads one.
    if parts.headers.get_all(header::HOST).iter().nth(1).is_some() {
        return status_only(StatusCode::BAD_REQUEST);
    }
    // RFC 9112 §3.2: so is an HTTP/1.1 request without Host. An HTTP/1.0 request without one meets the Host check.
    if parts.version == Version::HTTP_11 && !parts.headers.contains_key(header::HOST) {
        return status_only(StatusCode::BAD_REQUEST);
    }
    if !inner.config.all_interfaces
        && !host::admits(parts.headers.get(header::HOST).map(HeaderValue::as_bytes), inner.port)
    {
        return status_only(StatusCode::MISDIRECTED_REQUEST);
    }
    let upgrade = if parts.method == Method::GET && is_upgrade(&parts.headers) {
        // RFC 6455 §4.2.2, §4.4: another version gets 426 with the version the server understands.
        if websocket::other_version(&parts.headers) {
            return websocket::unsupported_version(status_only(StatusCode::UPGRADE_REQUIRED));
        }
        websocket::Upgrade::from_parts(&mut parts)
    } else {
        None
    };
    let id = inner.next_id.fetch_add(1, Ordering::Relaxed);
    let (decide, decision) = oneshot::channel();
    inner.pending.lock().unwrap().insert(id, decide);
    // The body waits for the host's reads (Server::read) until the request completes.
    let (ended, ending) = watch::channel(());
    inner.requests.lock().unwrap().insert(id, (Some(body.into_data_stream()), ending));
    let mut guard = RequestGuard { inner: inner.clone(), id, armed: true, _ended: ended };
    let target = parts.uri.path_and_query().map_or("/", |target| target.as_str());
    inner.notify(|handler| {
        handler.request(&RequestHead {
            id,
            method: &parts.method,
            target,
            headers: &parts.headers,
            remote: peer.remote,
            local: peer.local,
            websocket: upgrade.is_some(),
        });
    });
    let Ok(decision) = decision.await else {
        // The host dropped the request: the server stopped or the host aborted it.
        guard.disarm();
        return status_only(StatusCode::SERVICE_UNAVAILABLE);
    };
    match decision {
        Decision::Respond { status, mut headers, payload } => {
            defaults(&mut headers);
            match payload {
                Payload::Empty => {
                    guard.disarm();
                    let mut response = Response::new(AxumBody::empty());
                    *response.status_mut() = status;
                    *response.headers_mut() = headers;
                    response
                }
                Payload::Bytes(bytes) => {
                    guard.disarm();
                    let mut response = Response::new(AxumBody::from(bytes));
                    *response.status_mut() = status;
                    *response.headers_mut() = headers;
                    response
                }
                Payload::File(path) => {
                    guard.disarm();
                    files::respond(path, status, headers, &parts.headers, &parts.method).await
                }
                Payload::Stream(receiver) => {
                    // The guard moves into the body: dropping an unfinished body reports the abort.
                    let body = AxumBody::from_stream(stream::unfold(
                        (receiver, guard),
                        |(mut receiver, mut guard)| async move {
                            match receiver.recv().await {
                                Some(Ok(chunk)) => Some((Ok::<Bytes, io::Error>(chunk), (receiver, guard))),
                                Some(Err(error)) => {
                                    guard.disarm();
                                    Some((Err(error), (receiver, guard)))
                                }
                                None => {
                                    guard.disarm();
                                    None
                                }
                            }
                        },
                    ));
                    let mut response = Response::new(body);
                    *response.status_mut() = status;
                    *response.headers_mut() = headers;
                    response
                }
            }
        }
        Decision::Accept { protocol, mut headers, socket } => {
            guard.disarm();
            let Some(upgrade) = upgrade else {
                inner.sockets.lock().unwrap().remove(&id);
                return status_only(StatusCode::BAD_REQUEST);
            };
            defaults(&mut headers);
            let mut response = websocket::upgrade(&inner, socket, upgrade, protocol);
            for (name, value) in &headers {
                response.headers_mut().entry(name).or_insert_with(|| value.clone());
            }
            response
        }
    }
}
