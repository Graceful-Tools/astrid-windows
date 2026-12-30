//! A project's member edits several tasks at once on a list they have no seat on — task `55f16269`
//! (ADEV-1512, core ADEV-1507, web ADEV-1503).
//!
//! The rule is `astrid_core::permissions::access_in` and is specified there. This locks it **at the
//! pin**, through the command the shell's selection sends, word for word: a pin moved back to a
//! core without the rule skips every task and fails here. The change is then synced against a
//! server that keeps what it is sent, because an edit that is applied here and refused there is
//! undone by the next pass.

use std::sync::{Arc, Mutex};

use astrid_core::api::{HttpRequest, HttpResponse, HttpTransport, Method, TransportError};
use astrid_core::app::{App, Config};
use astrid_core::platform::{MemorySecureStore, SystemClock};
use async_trait::async_trait;
use serde_json::{json, Value};

/// A server holding two tasks, a list and its project, which stores the changes sent to it.
struct Server {
    list: Value,
    project: Value,
    tasks: Mutex<Vec<Value>>,
    writes: Mutex<Vec<String>>,
}

impl Server {
    fn new(list: Value, project: Value) -> Arc<Self> {
        let task = |id: &str| {
            json!({
                "id": id, "title": id, "priority": 0, "creatorId": "sam", "listIds": ["l1"],
                "updatedAt": "2026-12-29T12:00:00Z",
            })
        };
        Arc::new(Server {
            list,
            project,
            tasks: Mutex::new(vec![task("a"), task("b")]),
            writes: Mutex::new(Vec::new()),
        })
    }

    fn priorities(&self) -> Vec<i64> {
        let tasks = self.tasks.lock().expect("lock");
        tasks
            .iter()
            .map(|task| task["priority"].as_i64().expect("a priority"))
            .collect()
    }
}

/// The transport the app owns; the test keeps the other handle on the same server.
struct Wire(Arc<Server>);

#[async_trait]
impl HttpTransport for Wire {
    async fn send(&self, request: HttpRequest) -> Result<HttpResponse, TransportError> {
        let server = &self.0;
        let path = request
            .url
            .trim_start_matches("https://astrid.invalid")
            .split('?')
            .next()
            .unwrap_or_default();
        let (status, body) = if request.method == Method::Get {
            match path {
                "/api/v1/lists" => (200, json!({ "lists": [server.list] })),
                "/api/v1/projects" => (200, json!({ "projects": [server.project] })),
                "/api/v1/tasks" => {
                    let tasks = server.tasks.lock().expect("lock").clone();
                    let total = tasks.len();
                    (200, json!({ "tasks": tasks, "meta": { "total": total } }))
                }
                _ => (404, json!({ "error": "no such route" })),
            }
        } else {
            server
                .writes
                .lock()
                .expect("lock")
                .push(format!("{} {path}", request.method.as_str()));
            let sent: Value =
                serde_json::from_slice(&request.body.unwrap_or_default()).unwrap_or_default();
            let mut tasks = server.tasks.lock().expect("lock");
            let id = path.trim_start_matches("/api/v1/tasks/");
            match tasks.iter_mut().find(|task| task["id"] == id) {
                Some(task) => {
                    if let Some(priority) = sent.get("priority") {
                        task["priority"] = priority.clone();
                    }
                    task["updatedAt"] = json!("2026-12-29T12:05:00Z");
                    (200, json!({ "task": task.clone(), "meta": {} }))
                }
                None => (404, json!({ "error": "no such task" })),
            }
        };
        Ok(HttpResponse {
            status,
            headers: vec![("content-type".into(), "application/json".into())],
            body: body.to_string().into_bytes(),
        })
    }
}

async fn call(app: &App, command: Value) -> Value {
    serde_json::from_str(&app.run_json(&command.to_string()).await).expect("valid JSON")
}

/// Signed in as `me`, with everything the server holds already synced: the project's people come
/// from the sync, as they do in the app, and not from a hand on the cache.
async fn synced_app(server: &Arc<Server>) -> App {
    let config: Config = serde_json::from_value(json!({
        "cachePath": ":memory:",
        "baseUrl": "https://astrid.invalid",
    }))
    .expect("the shell's config shape");
    let app = App::with_parts(
        &config,
        Arc::new(MemorySecureStore::new()),
        Arc::new(Wire(server.clone())),
        Arc::new(SystemClock),
    )
    .expect("an in-memory cache always opens");
    app.store()
        .set_metadata("account.current-user", r#"{"id":"me","name":"Jon"}"#)
        .expect("stores");
    let answer = call(&app, json!({ "kind": "sync" })).await;
    assert_eq!(cached_priorities(&app), [0, 0], "{answer}");
    app
}

fn cached_priorities(app: &App) -> Vec<i64> {
    ["a", "b"]
        .iter()
        .map(|id| {
            let task = app.store().task(id).expect("reads").expect("is cached");
            serde_json::to_value(task).expect("serialises")["priority"]
                .as_i64()
                .expect("a priority")
        })
        .collect()
}

fn project_with(member: &str) -> Value {
    json!({
        "id": "p1", "name": "Launch", "ownerId": "sam",
        "members": [{ "userId": member, "role": "member" }],
    })
}

fn list_with(seats: Value) -> Value {
    json!({
        "id": "l1", "name": "Web", "ownerId": "sam", "projectId": "p1", "privacy": "SHARED",
        "listMembers": seats,
    })
}

async fn set_both_to_high(app: &App) -> Value {
    let answer = call(
        app,
        json!({
            "kind": "applySelection",
            "taskIds": ["a", "b"],
            "action": { "kind": "setPriority", "priority": 3 },
        }),
    )
    .await;
    assert_eq!(answer["ok"], true, "{answer}");
    answer["value"].clone()
}

#[tokio::test]
async fn task_55f16269_a_project_member_with_no_seat_changes_both_and_they_stay_changed() {
    let server = Server::new(list_with(json!([])), project_with("me"));
    let app = synced_app(&server).await;

    let answer = set_both_to_high(&app).await;
    assert_eq!(answer["applied"], json!(["a", "b"]), "{answer}");
    assert_eq!(answer["skipped"], json!([]), "{answer}");

    let synced = call(&app, json!({ "kind": "sync" })).await;
    assert_eq!(
        server.priorities(),
        [3, 3],
        "the server was sent both; writes {:?}, sync {synced}",
        server.writes.lock().expect("lock")
    );
    assert_eq!(cached_priorities(&app), [3, 3], "{synced}");
}

#[tokio::test]
async fn task_55f16269_a_read_only_seat_with_no_project_role_still_changes_none() {
    let server = Server::new(
        list_with(json!([{ "userId": "me", "role": "viewer" }])),
        project_with("dana"),
    );
    let app = synced_app(&server).await;

    let answer = set_both_to_high(&app).await;
    assert_eq!(answer["applied"], json!([]), "{answer}");
    assert_eq!(
        answer["skipped"],
        json!([
            { "id": "a", "reason": "cannotEdit" },
            { "id": "b", "reason": "cannotEdit" },
        ]),
        "{answer}"
    );

    call(&app, json!({ "kind": "sync" })).await;
    assert_eq!(cached_priorities(&app), [0, 0]);
    let writes = server.writes.lock().expect("lock");
    assert!(
        !writes.iter().any(|write| write.contains("/api/v1/tasks/")),
        "nothing was sent: {writes:?}"
    );
}
