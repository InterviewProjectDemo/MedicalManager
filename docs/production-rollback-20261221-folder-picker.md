# Production rollback — folder picker, 21 December 2026

Taken before the deploy that opens Select folder in the browser, so a folder on the patient's computer can be read on the production server. The image below was the healthy task on ECS before `:latest` moved. Restoring it brings back the server-side folder button, which does not open a folder window on the production server.

| | |
| --- | --- |
| Date | 2026-12-21 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/a77034406f0f4257a530838f844f37ab` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261221-pre-folder-picker` |
| Image digest | `sha256:c8ed9817c2e73b2b5646603b5784b1ffda98490fb8b164b7f30e234535c9a013` |
| linux/amd64 manifest | `sha256:a346b8d3706738b64d1e8f0a27d170167e662e1593b5b6074f5f1778dbadeca7` |
| Git branch | `registration-update-video-instruction-added` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261221-pre-folder-picker"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Wait until the service rollout is `COMPLETED` and the running task reports `HEALTHY`.
